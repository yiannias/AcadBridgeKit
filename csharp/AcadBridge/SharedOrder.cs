using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace AcadBridge;

internal interface ISharedMenuItems
{
    int Count { get; }
    string? GetTag(int index);
    string? GetMacro(int index);
    string GetLabel(int index);
    void SetTag(int index, string tag);
    void SetMacro(int index, string macro);
    void SetLabel(int index, string label);
    // Implementations must write the tag to the item that was inserted, not to an index.
    void Insert(int index, string label, string macro, string tag, Action<Exception> reportTagWriteFailure);
    void Delete(int index);
}

internal static class SharedOrder
{
    private const string TagPrefix = "AcadBridgeKit_";
    private const int OrderDigits = 4;
    private static readonly int NameOffset = TagPrefix.Length + OrderDigits + 1;
    // Match caret control codes separately so ^C^COPEN yields the word OPEN.
    private static readonly Regex MacroWords = new(@"\^[A-Za-z]|(?<word>[\p{L}\p{M}\p{Nd}_-]+)");

    public static string MakeTag(int order, string commandName)
    {
        if (order < 0 || order > 9999)
            throw new ArgumentOutOfRangeException(nameof(order));
        if (string.IsNullOrEmpty(commandName))
            throw new ArgumentException("A command name is required.", nameof(commandName));

        var name = commandName.ToCharArray();
        for (var index = 0; index < name.Length; index++)
        {
            if (!IsTagCharacter(name[index]))
                name[index] = '_';
        }

        return TagPrefix + order.ToString("D4", CultureInfo.InvariantCulture) + "_" + new string(name);
    }

    public static bool CanUseMenu(ISharedMenuItems menu, string macro)
    {
        for (var index = 0; index < menu.Count; index++)
        {
            if (HasTagPrefix(ReadTag(menu, index)) || menu.GetMacro(index) == macro)
                return true;
        }

        return menu.Count == 0;
    }

    public static bool IsLegacyMenu(ISharedMenuItems menu, string title, IReadOnlyList<string> legacyTitles,
        string commandName, IReadOnlyList<string> legacyCommandNames)
    {
        if (!legacyTitles.Contains(title, StringComparer.Ordinal)) return false;

        for (var index = 0; index < menu.Count; index++)
        {
            var macro = menu.GetMacro(index);
            if (macro is null) continue;

            foreach (Match match in MacroWords.Matches(macro))
            {
                var word = match.Groups["word"];
                if (!word.Success) continue;

                var name = word.Value;
                if (MatchesCommand(name, commandName) || legacyCommandNames.Any(legacy => MatchesCommand(name, legacy)))
                    return true;
            }
        }

        return false;
    }

    public static void InstallMenuItem(ISharedMenuItems menu, string label, string macro, string tag,
        Action<Exception> reportTagWriteFailure)
    {
        var existingIndex = FindMenuItem(menu, macro, tag);
        var tags = new string?[menu.Count];
        for (var index = 0; index < tags.Length; index++)
            tags[index] = ReadTag(menu, index);

        var targetIndex = FindTargetIndex(tags, tag, existingIndex);
        if (existingIndex != targetIndex)
        {
            if (existingIndex >= 0)
                menu.Delete(existingIndex);
            menu.Insert(targetIndex, label, macro, tag, reportTagWriteFailure);
            return;
        }

        if (tags[existingIndex] != tag)
            TryWriteTag(menu, existingIndex, tag, reportTagWriteFailure);
        if (menu.GetMacro(existingIndex) != macro)
            menu.SetMacro(existingIndex, macro);
        if (menu.GetLabel(existingIndex) != label)
            menu.SetLabel(existingIndex, label);
    }

    public static bool RemoveMenuItem(ISharedMenuItems menu, string macro, string tag)
    {
        var index = FindMenuItem(menu, macro, tag);
        if (index < 0) return false;

        menu.Delete(index);
        return true;
    }

    public static int FindButton(IReadOnlyList<string?> ids, string tag)
    {
        for (var index = 0; index < ids.Count; index++)
        {
            if (HasSameName(ids[index], tag))
                return index;
        }

        return -1;
    }

    // Returns the insertion index in the list after removing the current item,
    // if there is one. Keep its slot if the tagged items already bracket it.
    public static int FindTargetIndex(IReadOnlyList<string?> tags, string tag, int existingIndex)
    {
        var firstGreater = tags.Count;
        var lastSmaller = -1;
        for (var index = 0; index < tags.Count; index++)
        {
            var other = tags[index];
            if (index == existingIndex || !IsOrderedTag(other)) continue;

            if (string.Compare(other, tag, StringComparison.OrdinalIgnoreCase) > 0)
                firstGreater = Math.Min(firstGreater, index);
            else
                lastSmaller = index;
        }

        if (lastSmaller < existingIndex && existingIndex < firstGreater)
            return existingIndex;

        return existingIndex >= 0 && existingIndex < firstGreater ? firstGreater - 1 : firstGreater;
    }

    private static int FindMenuItem(ISharedMenuItems menu, string macro, string tag)
    {
        for (var index = 0; index < menu.Count; index++)
        {
            if (HasSameName(ReadTag(menu, index), tag) || menu.GetMacro(index) == macro)
                return index;
        }

        return -1;
    }

    private static bool MatchesCommand(string word, string commandName) =>
        string.Equals(word, commandName, StringComparison.OrdinalIgnoreCase) ||
        (word.Length > 1 && word[0] == '_' &&
            string.Equals(word.Substring(1), commandName, StringComparison.OrdinalIgnoreCase));

    private static string? ReadTag(ISharedMenuItems menu, int index)
    {
        try
        {
            return menu.GetTag(index);
        }
        catch (Exception)
        {
            // Some menu items, such as separators, can reject this property.
            return null;
        }
    }

    private static void TryWriteTag(ISharedMenuItems menu, int index, string tag, Action<Exception> reportFailure)
    {
        try
        {
            menu.SetTag(index, tag);
        }
        catch (Exception ex)
        {
            reportFailure(ex);
        }
    }

    private static bool HasSameName(string? candidate, string tag) =>
        candidate is not null && IsOrderedTag(candidate) &&
        string.Equals(candidate.Substring(NameOffset), tag.Substring(NameOffset), StringComparison.OrdinalIgnoreCase);

    private static bool HasTagPrefix(string? tag) =>
        tag is not null && tag.StartsWith(TagPrefix, StringComparison.Ordinal);

    private static bool IsOrderedTag(string? tag)
    {
        if (tag is null || tag.Length <= NameOffset || !HasTagPrefix(tag) || tag[NameOffset - 1] != '_')
            return false;

        for (var index = TagPrefix.Length; index < NameOffset - 1; index++)
        {
            if (tag[index] < '0' || tag[index] > '9')
                return false;
        }

        for (var index = NameOffset; index < tag.Length; index++)
        {
            if (!IsTagCharacter(tag[index]))
                return false;
        }

        return true;
    }

    private static bool IsTagCharacter(char value) =>
        value is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_';
}
