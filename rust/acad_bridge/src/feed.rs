//! Background poll loop for a product's change feed (about one poll per second).
//!
//! The product supplies the poll function and maps its own response into [`FeedPoll`].
//! The feed reports connection loss after a few failures in a row, sends a resync when
//! the connector says its history was reset, and sends one last check-in on stop.

use std::{
    sync::{
        atomic::{AtomicBool, Ordering},
        mpsc, Arc, Mutex,
    },
    thread,
    time::Duration,
};

/// One poll's outcome, as the product's response maps into the feed's terms.
#[derive(Debug, Clone)]
pub enum FeedPoll<E> {
    /// New events up to `head`. `reset` means the connector lost its history: resync.
    Events { head: u64, reset: bool, events: Vec<E> },
    /// The connector answered with an error. Counts as a failed poll.
    Error(String),
    /// Some other answer. Neither a success nor a failure.
    Other,
}

/// What the feed thread reports to the window.
#[derive(Debug, Clone)]
pub enum FeedMessage<E> {
    Events(Vec<E>),
    Resync,
    Down(String),
    Up,
}

/// Consecutive failed polls before the connection counts as lost. A single slow
/// request in the connector can make a poll or two fail without anything being wrong.
pub const FAILURES_BEFORE_DOWN: u32 = 3;

#[derive(Debug, Clone)]
pub struct FeedState {
    pub since: Option<u64>,
    pub connected: bool,
    /// Failed polls in a row since the last successful one.
    pub failures: u32,
}

impl Default for FeedState {
    fn default() -> Self {
        Self {
            since: None,
            connected: true,
            failures: 0,
        }
    }
}

/// Folds one poll outcome into the feed state and returns the messages to deliver.
pub fn step<E>(state: &mut FeedState, outcome: Result<FeedPoll<E>, String>) -> Vec<FeedMessage<E>> {
    let mut out = Vec::new();
    match outcome {
        Ok(FeedPoll::Events { head, reset, events }) => {
            state.failures = 0;
            if !state.connected {
                state.connected = true;
                out.push(FeedMessage::Up);
            }
            state.since = Some(head);
            if reset {
                out.push(FeedMessage::Resync);
            } else if !events.is_empty() {
                out.push(FeedMessage::Events(events));
            }
        }
        Ok(FeedPoll::Error(error)) | Err(error) => {
            state.failures = state.failures.saturating_add(1);
            if state.connected && state.failures >= FAILURES_BEFORE_DOWN {
                state.connected = false;
                out.push(FeedMessage::Down(error));
            }
        }
        Ok(FeedPoll::Other) => {}
    }
    out
}

pub struct FeedHandle {
    stop: Arc<AtomicBool>,
    paused: Arc<AtomicBool>,
    /// Closed (sender dropped) when the feed thread has finished, last poll included.
    done: Option<mpsc::Receiver<()>>,
}

impl FeedHandle {
    pub fn stop(&self) {
        self.stop.store(true, Ordering::SeqCst);
    }

    pub fn set_paused(&self, paused: bool) {
        self.paused.store(paused, Ordering::SeqCst);
    }

    /// Stops the feed and waits at most `cap` for its last (empty) report to go
    /// out. Returns whether the thread finished in time.
    pub fn stop_and_wait(&mut self, cap: Duration) -> bool {
        self.stop();
        match self.done.take() {
            Some(done) => matches!(
                done.recv_timeout(cap),
                Ok(()) | Err(mpsc::RecvTimeoutError::Disconnected)
            ),
            None => true,
        }
    }
}

/// The poll loop until `stop` is set. Then the window is going away and nothing it
/// holds can be applied any more, so the shared pending report is cleared and, unless
/// the connector is already unreachable, one last poll tells it that nothing is
/// pending: a close right after the window is gone is then not refused on the
/// strength of a stale report.
fn run_feed<P, E, Poll, Deliver>(
    pending: &Mutex<Vec<P>>,
    stop: &AtomicBool,
    paused: &AtomicBool,
    mut poll: Poll,
    deliver: Deliver,
) where
    P: Clone,
    Poll: FnMut(Option<u64>, Vec<P>) -> Result<FeedPoll<E>, String>,
    Deliver: Fn(FeedMessage<E>),
{
    let mut state = FeedState::default();
    while !stop.load(Ordering::SeqCst) {
        let snapshot = pending
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner())
            .clone();
        // A pause never stops the check-in while anything is pending: without it
        // the connector would let a protected close go through.
        let skipped = paused.load(Ordering::SeqCst) && snapshot.is_empty();
        if !skipped {
            let outcome = poll(state.since, snapshot);
            for message in step(&mut state, outcome) {
                deliver(message);
            }
        }
        // Sleep ~1 second in short slices so stop() takes effect promptly, and a
        // skipped poll happens as soon as the pause ends or something becomes pending.
        for _ in 0..20 {
            if stop.load(Ordering::SeqCst) {
                break;
            }
            if skipped
                && (!paused.load(Ordering::SeqCst)
                    || !pending
                        .lock()
                        .unwrap_or_else(|poisoned| poisoned.into_inner())
                        .is_empty())
            {
                break;
            }
            thread::sleep(Duration::from_millis(50));
        }
    }
    pending
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner())
        .clear();
    if state.connected {
        let _ = poll(state.since, Vec::new());
    }
}

/// Starts the background poll loop (about one poll per second).
///
/// `pending` is the report sent with every poll; the product fills it in.
/// `poll` performs one request and maps the answer into [`FeedPoll`]. `deliver` receives
/// each [`FeedMessage`] from the feed thread.
pub fn spawn_feed<P, E, Poll, Deliver>(
    pending: Arc<Mutex<Vec<P>>>,
    poll: Poll,
    deliver: Deliver,
) -> FeedHandle
where
    P: Clone + Send + 'static,
    E: Send + 'static,
    Poll: FnMut(Option<u64>, Vec<P>) -> Result<FeedPoll<E>, String> + Send + 'static,
    Deliver: Fn(FeedMessage<E>) + Send + 'static,
{
    let stop = Arc::new(AtomicBool::new(false));
    let paused = Arc::new(AtomicBool::new(false));
    let (done_tx, done) = mpsc::channel();
    let handle = FeedHandle {
        stop: stop.clone(),
        paused: paused.clone(),
        done: Some(done),
    };
    thread::spawn(move || {
        run_feed(&pending, &stop, &paused, poll, deliver);
        let _ = done_tx.send(());
    });
    handle
}

#[cfg(test)]
mod tests {
    use super::*;

    /// Stand-in for a product's event and pending-row types.
    #[derive(Debug, Clone, PartialEq)]
    struct Ev(u64);

    #[derive(Debug, Clone, PartialEq)]
    struct Row {
        id: String,
        count: usize,
    }

    fn row(id: &str, count: usize) -> Row {
        Row {
            id: id.into(),
            count,
        }
    }

    fn events(head: u64, reset: bool, n: usize) -> Result<FeedPoll<Ev>, String> {
        Ok(FeedPoll::Events {
            head,
            reset,
            events: (0..n).map(|i| Ev(head - (n - i) as u64 + 1)).collect(),
        })
    }

    #[test]
    fn stopping_clears_the_report_and_sends_one_last_empty_poll() {
        let pending = Mutex::new(vec![row("A", 2)]);
        let stop = Arc::new(AtomicBool::new(false));
        let paused = AtomicBool::new(false);
        let mut calls: Vec<(Option<u64>, Vec<(String, usize)>)> = Vec::new();
        let stopper = stop.clone();
        run_feed(
            &pending,
            &stop,
            &paused,
            |since, report: Vec<Row>| {
                calls.push((since, report.into_iter().map(|r| (r.id, r.count)).collect()));
                stopper.store(true, Ordering::SeqCst);
                events(4, false, 0)
            },
            |_: FeedMessage<Ev>| {},
        );
        assert_eq!(
            calls,
            vec![(None, vec![("A".to_string(), 2)]), (Some(4), Vec::new())]
        );
        assert!(pending.lock().unwrap().is_empty());
    }

    #[test]
    fn a_disconnected_feed_stops_without_a_last_poll() {
        let pending: Mutex<Vec<Row>> = Mutex::new(vec![row("A", 2)]);
        let stop = Arc::new(AtomicBool::new(false));
        let paused = AtomicBool::new(false);
        let mut calls = 0;
        let stopper = stop.clone();
        run_feed(
            &pending,
            &stop,
            &paused,
            |_, _: Vec<Row>| {
                calls += 1;
                // Disconnected only after FAILURES_BEFORE_DOWN failures in a row.
                if calls == FAILURES_BEFORE_DOWN {
                    stopper.store(true, Ordering::SeqCst);
                }
                Err::<FeedPoll<Ev>, _>("gone".into())
            },
            |_: FeedMessage<Ev>| {},
        );
        assert_eq!(calls, FAILURES_BEFORE_DOWN, "connector is gone: no last poll");
        assert!(pending.lock().unwrap().is_empty());
    }

    #[test]
    fn stop_and_wait_gives_up_after_the_cap_when_the_last_poll_hangs() {
        let pending: Arc<Mutex<Vec<Row>>> = Arc::new(Mutex::new(Vec::new()));
        let polls = Arc::new(std::sync::atomic::AtomicUsize::new(0));
        let counter = polls.clone();
        let mut handle = spawn_feed(
            pending,
            move |_, _: Vec<Row>| {
                if counter.fetch_add(1, Ordering::SeqCst) > 0 {
                    thread::sleep(Duration::from_secs(5));
                }
                events(1, false, 0)
            },
            |_: FeedMessage<Ev>| {},
        );
        while polls.load(Ordering::SeqCst) == 0 {
            thread::sleep(Duration::from_millis(5));
        }
        let started = std::time::Instant::now();
        assert!(!handle.stop_and_wait(Duration::from_millis(100)));
        assert!(started.elapsed() < Duration::from_secs(2));
    }

    #[test]
    fn stop_and_wait_reports_a_finished_last_poll() {
        let pending = Arc::new(Mutex::new(vec![row("A", 1)]));
        let mut handle = spawn_feed(
            pending.clone(),
            |_, _: Vec<Row>| events(1, false, 0),
            |_: FeedMessage<Ev>| {},
        );
        assert!(handle.stop_and_wait(Duration::from_secs(5)));
        assert!(pending.lock().unwrap().is_empty());
    }

    #[test]
    fn first_poll_reset_resyncs_and_records_head() {
        let mut state = FeedState::default();
        let out: Vec<FeedMessage<Ev>> = step(&mut state, events(5, true, 0));
        assert_eq!(state.since, Some(5));
        assert!(matches!(out.as_slice(), [FeedMessage::Resync]));
    }

    #[test]
    fn new_events_are_delivered_and_since_advances() {
        let mut state = FeedState::default();
        let out: Vec<FeedMessage<Ev>> = step(&mut state, events(7, false, 2));
        assert_eq!(state.since, Some(7));
        match out.as_slice() {
            [FeedMessage::Events(e)] => assert_eq!(e.len(), 2),
            _ => panic!("expected one Events message"),
        }
    }

    #[test]
    fn empty_events_deliver_nothing() {
        let mut state = FeedState::default();
        let out: Vec<FeedMessage<Ev>> = step(&mut state, events(7, false, 0));
        assert!(out.is_empty());
        assert_eq!(state.since, Some(7));
    }

    #[test]
    fn three_failures_in_a_row_report_down_once_and_recovery_reports_up_then_events() {
        let mut state = FeedState::default();
        assert!(step::<Ev>(&mut state, Err("busy".into())).is_empty());
        assert!(step::<Ev>(&mut state, Ok(FeedPoll::Error("busy".into()))).is_empty());
        assert!(state.connected, "two failures are not a lost connection");
        let out: Vec<FeedMessage<Ev>> = step(&mut state, Err("gone".into()));
        assert!(matches!(out.as_slice(), [FeedMessage::Down(e)] if e == "gone"));
        assert!(!state.connected);
        assert!(step::<Ev>(&mut state, Err("gone".into())).is_empty());
        assert!(step::<Ev>(&mut state, Ok(FeedPoll::Error("bad".into()))).is_empty());
        let out: Vec<FeedMessage<Ev>> = step(&mut state, events(9, false, 1));
        assert!(state.connected);
        assert!(matches!(
            out.as_slice(),
            [FeedMessage::Up, FeedMessage::Events(e)] if e.len() == 1
        ));
    }

    #[test]
    fn other_answers_neither_count_as_a_failure_nor_reset_the_count() {
        let mut state = FeedState::default();
        assert!(step::<Ev>(&mut state, Err("busy".into())).is_empty());
        assert!(step::<Ev>(&mut state, Ok(FeedPoll::Other)).is_empty());
        assert!(step::<Ev>(&mut state, Err("busy".into())).is_empty());
        assert!(state.connected, "two failures so far, Other did not count");
        let out: Vec<FeedMessage<Ev>> = step(&mut state, Err("busy".into()));
        assert!(matches!(out.as_slice(), [FeedMessage::Down(e)] if e == "busy"));
        assert!(!state.connected, "the third failure still counts");
    }

    #[test]
    fn two_failures_then_a_success_report_nothing() {
        let mut state = FeedState::default();
        assert!(step::<Ev>(&mut state, Err("busy".into())).is_empty());
        assert!(step::<Ev>(&mut state, Err("busy".into())).is_empty());
        assert!(step::<Ev>(&mut state, events(3, false, 0)).is_empty());
        assert!(state.connected);
        // The count starts again after a success.
        assert!(step::<Ev>(&mut state, Err("busy".into())).is_empty());
        assert!(step::<Ev>(&mut state, Err("busy".into())).is_empty());
        assert!(state.connected);
    }

    #[test]
    fn a_paused_feed_still_polls_while_anything_is_pending() {
        let pending = Mutex::new(vec![row("A", 2)]);
        let stop = Arc::new(AtomicBool::new(false));
        let paused = AtomicBool::new(true);
        let mut polls = 0;
        let stopper = stop.clone();
        // A paused feed that never polls must not hang the test.
        let watchdog = stop.clone();
        thread::spawn(move || {
            thread::sleep(Duration::from_millis(2500));
            watchdog.store(true, Ordering::SeqCst);
        });
        run_feed(
            &pending,
            &stop,
            &paused,
            |_, report: Vec<Row>| {
                if !report.is_empty() {
                    polls += 1;
                    stopper.store(true, Ordering::SeqCst);
                }
                events(1, false, 0)
            },
            |_: FeedMessage<Ev>| {},
        );
        assert_eq!(polls, 1, "the check-in went out although paused");
    }

    #[test]
    fn unpausing_polls_promptly_instead_of_after_the_full_interval() {
        let pending: Arc<Mutex<Vec<Row>>> = Arc::new(Mutex::new(Vec::new()));
        let polls = Arc::new(std::sync::atomic::AtomicUsize::new(0));
        let counter = polls.clone();
        let mut handle = spawn_feed(
            pending,
            move |_, _: Vec<Row>| {
                counter.fetch_add(1, Ordering::SeqCst);
                events(1, false, 0)
            },
            |_: FeedMessage<Ev>| {},
        );
        handle.set_paused(true);
        // The first poll may already have happened before the pause took effect.
        thread::sleep(Duration::from_millis(1500));
        let before = polls.load(Ordering::SeqCst);
        handle.set_paused(false);
        let started = std::time::Instant::now();
        while polls.load(Ordering::SeqCst) == before && started.elapsed() < Duration::from_secs(3) {
            thread::sleep(Duration::from_millis(5));
        }
        let waited = started.elapsed();
        handle.stop_and_wait(Duration::from_secs(2));
        assert!(
            waited < Duration::from_millis(600),
            "polled {waited:?} after unpausing"
        );
    }
}
