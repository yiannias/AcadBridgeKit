using Xunit;

namespace AcadBridge;

public sealed class SharedOrderTests
{
    [Theory]
    [InlineData(0, 1, 2)]
    [InlineData(0, 2, 1)]
    [InlineData(1, 0, 2)]
    [InlineData(1, 2, 0)]
    [InlineData(2, 0, 1)]
    [InlineData(2, 1, 0)]
    public void EveryLoadOrderGivesTheSameMenuAndButtonOrder(int first, int second, int third)
    {
        var products = new[] { (Name: "Zulu", Order: 30), (Name: "Alpha", Order: 30), (Name: "Middle", Order: 5) };
        var menu = new FakeMenu();
        var buttons = new List<string?>();
        foreach (var productIndex in new[] { first, second, third })
        {
            var (name, order) = products[productIndex];
            Install(menu, name, order);
            InstallButton(buttons, SharedOrder.MakeTag(order, name));
        }

        var expected = new[] { "AcadBridgeKit_0005_Middle", "AcadBridgeKit_0030_Alpha", "AcadBridgeKit_0030_Zulu" };
        Assert.Equal(expected, menu.Items.Select(item => item.Tag));
        Assert.Equal(expected, buttons);
    }

    [Fact]
    public void OneProductCanUseAnEmptyMenuAndPanel()
    {
        var menu = new FakeMenu();
        var buttons = new List<string?>();
        Assert.True(SharedOrder.CanUseMenu(menu, Macro("Solo")));

        Install(menu, "Solo", 5);
        InstallButton(buttons, SharedOrder.MakeTag(5, "Solo"));

        var item = Assert.Single(menu.Items);
        Assert.Equal("Solo", item.Label);
        Assert.Equal(Macro("Solo"), item.Macro);
        Assert.Equal("AcadBridgeKit_0005_Solo", item.Tag);
        Assert.Equal(item.Tag, Assert.Single(buttons));
        Assert.True(SharedOrder.CanUseMenu(menu, Macro("Another")));
    }

    [Fact]
    public void RunningAgainKeepsTheExistingItemAndButtonInPlace()
    {
        var first = new MenuItem("First", Macro("First"), "AcadBridgeKit_0000_First");
        var foreign = new MenuItem("Foreign", "OTHER ");
        var own = new MenuItem("Own", Macro("Own"), "AcadBridgeKit_0001_Own");
        var last = new MenuItem("Last", Macro("Last"), "AcadBridgeKit_0002_Last");
        var menu = new FakeMenu(first, foreign, own, last);
        var buttons = new List<string?> { first.Tag, null, own.Tag, last.Tag };

        for (var pass = 0; pass < 2; pass++)
        {
            Install(menu, "Own", 1);
            InstallButton(buttons, SharedOrder.MakeTag(1, "Own"));
        }

        Assert.Equal(0, menu.Changes);
        Assert.Same(own, menu.Items[2]);
        Assert.Equal(new[] { first.Tag, null, own.Tag, last.Tag }, buttons);
    }

    [Fact]
    public void ForeignMenuWithTheRequestedTitleCannotBeClaimed()
    {
        var matchingTitle = new FakeMenu(new MenuItem("Foreign", "OPEN ", "OtherKit_0001_Open"));

        Assert.False(SharedOrder.CanUseMenu(matchingTitle, Macro("Open")));
        Assert.False(SharedOrder.RemoveMenuItem(matchingTitle, Macro("Open"), SharedOrder.MakeTag(1, "Open")));
        Assert.Equal(0, matchingTitle.Changes);
    }

    [Theory]
    [InlineData("&Tools", "^C^C_oPeN ", true)]
    [InlineData("&Tools", "^c^cOPEN ", true)]
    [InlineData("&Tools", "\u0003\u0003_oLdOpEn ", true)]
    [InlineData("&Tools", "^C^C_ZOOM;_OLDOPEN;", true)]
    [InlineData("&tools", "^C^C_OPEN ", false)]
    [InlineData("Tools", "^C^C_OPEN ", false)]
    [InlineData("&Tools", "^C^C_OPENFILE ", false)]
    [InlineData("&Tools", "^C^C_REOPEN ", false)]
    [InlineData("&Tools", "^C^C_OTHER_OPEN ", false)]
    [InlineData("&Tools", "^C^C_OTHER-OPEN ", false)]
    [InlineData("&Tools", null, false)]
    public void LegacyMenuRequiresAnExactTitleAndAWholeCommandName(string title, string? macro, bool expected)
    {
        var menu = new FakeMenu(new MenuItem("Separator"), new MenuItem("Command", macro));

        Assert.Equal(expected, SharedOrder.IsLegacyMenu(menu, title, new[] { "&Tools" }, "Open", new[] { "OldOpen" }));
    }

    [Fact]
    public void InsertingAmongTaggedItemsPreservesForeignItemsAndCountsSeparators()
    {
        var foreign = new MenuItem("Foreign", "OTHER ", "OtherTag");
        var separator = new MenuItem("Separator");
        var menu = new FakeMenu(foreign, separator);
        Install(menu, "Last", 100);
        var last = menu.Items[2];

        Install(menu, "First", 10);

        Assert.Equal(new[] { "Foreign", "Separator", "First", "Last" }, menu.Items.Select(item => item.Label));
        Assert.Same(foreign, menu.Items[0]);
        Assert.Same(separator, menu.Items[1]);
        Assert.Same(last, menu.Items[3]);
        Assert.Equal(4, menu.Changes);
    }

    [Fact]
    public void UnreadableTagsAreTreatedAsUntagged()
    {
        var separator = new MenuItem("Separator") { FailsTagRead = true };
        var last = new MenuItem("Last", Macro("Last"), "AcadBridgeKit_0100_Last");
        var menu = new FakeMenu(separator, last);

        Assert.True(SharedOrder.CanUseMenu(menu, Macro("First")));
        Install(menu, "First", 10);

        Assert.Equal(new[] { "Separator", "First", "Last" }, menu.Items.Select(item => item.Label));
        Assert.True(SharedOrder.RemoveMenuItem(menu, Macro("First"), SharedOrder.MakeTag(10, "First")));
        Assert.Same(separator, menu.Items[0]);
        Assert.Same(last, menu.Items[1]);
    }

    [Fact]
    public void TagGoesOnTheInsertedItemEvenWhenAutoCadPlacesItElsewhere()
    {
        var ours = new MenuItem("Ours", Macro("Ours"), "AcadBridgeKit_0005_Ours");
        var foreign = new MenuItem("Foreign", "OTHER ");
        var later = new MenuItem("Later", Macro("Later"), "AcadBridgeKit_0009_Later");
        var menu = new FakeMenu(ours, foreign, later) { InsertAtInstead = 0 };

        Install(menu, "New", 7);

        Assert.Equal(new[] { "New", "Ours", "Foreign", "Later" }, menu.Items.Select(item => item.Label));
        Assert.Equal("AcadBridgeKit_0007_New", menu.Items[0].Tag);
        Assert.Equal("AcadBridgeKit_0005_Ours", ours.Tag);
        Assert.Null(foreign.Tag);
        Assert.Equal("AcadBridgeKit_0009_Later", later.Tag);
    }

    [Fact]
    public void FailedTagWriteLeavesNewItemUsableAndAllowsRetry()
    {
        var failure = new InvalidOperationException("Tag property rejected the write.");
        var menu = new FakeMenu { TagWriteFailure = failure };
        var reportedFailures = new List<Exception>();

        Install(menu, "Open", 10, reportedFailures.Add);

        var item = Assert.Single(menu.Items);
        Assert.Equal(Macro("Open"), item.Macro);
        Assert.Null(item.Tag);
        Assert.Same(failure, Assert.Single(reportedFailures));
        Assert.True(SharedOrder.CanUseMenu(menu, Macro("Open")));

        menu.TagWriteFailure = null;
        Install(menu, "Open", 10, reportedFailures.Add);

        Assert.Same(item, Assert.Single(menu.Items));
        Assert.Equal("AcadBridgeKit_0010_Open", item.Tag);
        Assert.Single(reportedFailures);
    }

    [Fact]
    public void FailedTagRefreshStillUpdatesExistingItem()
    {
        var old = new MenuItem("Old label", "^C^COPEN ", "AcadBridgeKit_0001_Open");
        var failure = new InvalidOperationException("Tag property rejected the write.");
        var menu = new FakeMenu(old) { TagWriteFailure = failure };
        var reportedFailures = new List<Exception>();

        Install(menu, "Open", 10, reportedFailures.Add);

        Assert.Same(old, Assert.Single(menu.Items));
        Assert.Equal("Open", old.Label);
        Assert.Equal(Macro("Open"), old.Macro);
        Assert.Equal("AcadBridgeKit_0001_Open", old.Tag);
        Assert.Same(failure, Assert.Single(reportedFailures));
    }

    [Fact]
    public void OldMacroAndLabelRefreshInPlaceWhenTheTagMatches()
    {
        var old = new MenuItem("Old label", "^C^COPEN ", "AcadBridgeKit_0010_Open");
        var menu = new FakeMenu(old);

        Install(menu, "Open", 10);

        Assert.Same(old, Assert.Single(menu.Items));
        Assert.Equal(Macro("Open"), old.Macro);
        Assert.Equal("Open", old.Label);
        Assert.Equal(2, menu.Changes);
    }

    [Fact]
    public void UntaggedItemWithTheExactMacroIsClaimedAndTagged()
    {
        var old = new MenuItem("Open", Macro("Open"));
        var menu = new FakeMenu(old);
        Assert.True(SharedOrder.CanUseMenu(menu, Macro("Open")));

        Install(menu, "Open", 10);

        Assert.Same(old, Assert.Single(menu.Items));
        Assert.Equal("AcadBridgeKit_0010_Open", old.Tag);
        Assert.Equal(1, menu.Changes);
    }

    [Fact]
    public void AnOrderChangeMovesOnlyTheMatchingMenuItemAndButton()
    {
        var menu = new FakeMenu();
        Install(menu, "Move", 1);
        Install(menu, "Keep", 10);
        var keep = menu.Items[1];
        var buttons = new List<string?> { menu.Items[0].Tag, keep.Tag };

        Install(menu, "Move", 20);
        InstallButton(buttons, SharedOrder.MakeTag(20, "Move"));

        Assert.Equal(new[] { "Keep", "Move" }, menu.Items.Select(item => item.Label));
        Assert.Same(keep, menu.Items[0]);
        Assert.Equal(7, menu.Changes);
        Assert.Equal(new[] { "AcadBridgeKit_0010_Keep", "AcadBridgeKit_0020_Move" }, buttons);
    }

    [Fact]
    public void UninstallOfOneOfThreeDeletesOnlyItsItem()
    {
        var menu = new FakeMenu();
        Install(menu, "First", 1);
        Install(menu, "Second", 2);
        Install(menu, "Third", 3);
        var first = menu.Items[0];
        var third = menu.Items[2];

        Assert.True(SharedOrder.RemoveMenuItem(menu, Macro("Second"), SharedOrder.MakeTag(22, "Second")));
        Assert.False(SharedOrder.RemoveMenuItem(menu, Macro("Second"), SharedOrder.MakeTag(22, "Second")));

        Assert.Equal(2, menu.Count);
        Assert.Same(first, menu.Items[0]);
        Assert.Same(third, menu.Items[1]);
        Assert.Equal(7, menu.Changes);
    }

    [Fact]
    public void TagsUseFourDigitsAndReplaceUnsupportedCharacters()
    {
        Assert.Equal("AcadBridgeKit_0000_A_9_b__", SharedOrder.MakeTag(0, "A-9_b.é"));
        Assert.Equal("AcadBridgeKit_9999_A", SharedOrder.MakeTag(9999, "A"));
        Assert.Throws<ArgumentOutOfRangeException>(() => SharedOrder.MakeTag(-1, "A"));
        Assert.Throws<ArgumentOutOfRangeException>(() => SharedOrder.MakeTag(10000, "A"));
    }

    private static string Macro(string name) => "\x03\x03" + name + " ";

    private static void Install(FakeMenu menu, string name, int order, Action<Exception>? reportTagWriteFailure = null) =>
        SharedOrder.InstallMenuItem(menu, name, Macro(name), SharedOrder.MakeTag(order, name),
            reportTagWriteFailure ?? (ex => throw new InvalidOperationException("Unexpected tag write failure.", ex)));

    private static void InstallButton(List<string?> buttons, string id)
    {
        var existingIndex = SharedOrder.FindButton(buttons, id);
        var targetIndex = SharedOrder.FindTargetIndex(buttons, id, existingIndex);
        if (existingIndex == targetIndex)
        {
            buttons[existingIndex] = id;
            return;
        }

        if (existingIndex >= 0)
            buttons.RemoveAt(existingIndex);
        buttons.Insert(targetIndex, id);
    }

    private sealed class MenuItem(string label, string? macro = null, string? tag = null)
    {
        public string Label { get; set; } = label;
        public string? Macro { get; set; } = macro;
        public string? Tag { get; set; } = tag;
        public bool FailsTagRead { get; init; }
    }

    private sealed class FakeMenu(params MenuItem[] items) : ISharedMenuItems
    {
        public List<MenuItem> Items { get; } = new(items);
        public int Changes { get; private set; }
        public Exception? TagWriteFailure { get; set; }
        // When set, Insert places the new item here instead of at the requested index.
        public int? InsertAtInstead { get; set; }
        public int Count => Items.Count;
        public string? GetTag(int index) => Items[index].FailsTagRead
            ? throw new InvalidOperationException("Tag property could not be read.")
            : Items[index].Tag;
        public string? GetMacro(int index) => Items[index].Macro;
        public string GetLabel(int index) => Items[index].Label;

        public void SetTag(int index, string tag)
        {
            if (TagWriteFailure is { } failure) throw failure;
            Items[index].Tag = tag;
            Changes++;
        }

        public void SetMacro(int index, string macro)
        {
            Items[index].Macro = macro;
            Changes++;
        }

        public void SetLabel(int index, string label)
        {
            Items[index].Label = label;
            Changes++;
        }

        public void Insert(int index, string label, string macro, string tag, Action<Exception> reportTagWriteFailure)
        {
            var item = new MenuItem(label, macro);
            Items.Insert(InsertAtInstead ?? index, item);
            Changes++;

            // Like the COM item, the tag is written to the object that was just inserted.
            if (TagWriteFailure is { } failure)
            {
                reportTagWriteFailure(failure);
                return;
            }

            item.Tag = tag;
            Changes++;
        }

        public void Delete(int index)
        {
            Items.RemoveAt(index);
            Changes++;
        }
    }
}
