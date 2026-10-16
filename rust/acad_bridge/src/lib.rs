//! Shared plumbing for AutoCAD plug-ins whose UI is a Rust/egui window.
//!
//! Product-agnostic: each product supplies its own request and response types, pipe name
//! and trace file name. Nothing here knows about layers, hatches or any `sdb_*` crate.

pub mod feed;
pub mod launch;
pub mod owner;
pub mod pipe;

pub use feed::{spawn_feed, step, FeedHandle, FeedMessage, FeedPoll, FeedState, FAILURES_BEFORE_DOWN};
pub use launch::{parse_launch_args, LaunchArgs};
pub use pipe::PipeClient;
