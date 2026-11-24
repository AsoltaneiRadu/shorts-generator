using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using Arsenal.Core;
using Arsenal.Data;
using Arsenal.Rag;
using Microsoft.Extensions.AI;

namespace Arsenal.Tools;

/// <summary>Mesajul curent al utilizatorului, setat de cod. Textul din surse nu ajunge aici.</summary>
public sealed class UserTurn
{
    public string Text { get; set; } = "";
}

/// <summary>Preferințele permise și citirea lor tipizată.</summary>
public static partial class Preferences
{
    public const string MaxSeconds = "max_seconds";
    public const string Tone = "tone";
    public const double DefaultMaxSeconds = 45;
    private static readonly string[] Tones = ["sober", "neutral", "energetic"];

    public static string? Problem(string key, string value) => key switch
    {
        MaxSeconds => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var s) && s is >= 15 and <= 60
            ? null : "max_seconds este un număr întreg între 15 și 60.",
        Tone => Tones.Contains(value) ? null : $"tone este unul din: {string.Join(", ", Tones)}.",
        _ => $"Preferințe permise: {MaxSeconds}, {Tone}."
    };

    public static double MaxSecondsOf(MemoryStore store) =>
        store.Preferences().TryGetValue(MaxSeconds, out var value) && Problem(MaxSeconds, value) is null
            ? int.Parse(value, CultureInfo.InvariantCulture) : DefaultMaxSeconds;

    /// <summary>Textul pentru model. Valorile sunt validate, deci nu pot conține instrucțiuni.</summary>
    public static string Describe(MemoryStore store)
    {
        var valid = store.Preferences().Where(p => Problem(p.Key, p.Value) is null).ToList();
        return valid.Count == 0 ? "none" : string.Join(", ", valid.Select(p => $"{p.Key}={p.Value}"));
    }

    public static bool AsksToRemember(string text) => Remember().IsMatch(text);
    public static bool AsksToDelete(string text) => Delete().IsMatch(text);

    [GeneratedRegex(@"\b(de acum|de azi|mereu|[țt]ine minte|memoreaz|re[țt]ine|salveaz|prefer|seteaz|schimb|max|ton\b|f[ăa]r[ăa]|remember|from now|always|save|set|prefer|tone)",
        RegexOptions.IgnoreCase)]
    private static partial Regex Remember();
    [GeneratedRegex(@"\b(uit[ăa]|[șsş]terge|elimin|reseteaz|forget|clear|delete|erase|reset)", RegexOptions.IgnoreCase)]
    private static partial Regex Delete();
}

public sealed record HistoryResult(IReadOnlyList<PublishedTopic> Published, IReadOnlyDictionary<string, string> Preferences);

public sealed class PublishHistoryTool(MemoryStore store)
{
    public AIFunction Create() => AIFunctionFactory.Create(Get, "get_publish_history");

    [Description("Returns the topics already published, newest first, and the user's saved preferences.")]
    internal ToolResult<HistoryResult> Get(
        [Description("How many topics to return, from 1 to 20.")] int limit = 10) =>
        limit is < 1 or > 20
            ? ToolResult<HistoryResult>.Fail("invalid_limit", "limit trebuie să fie între 1 și 20.")
            : ToolResult<HistoryResult>.Ok(new HistoryResult(store.Published(limit), store.Preferences()));
}

public sealed class ManageMemoryTool(MemoryStore store, UserTurn turn, Func<string, bool> confirm)
{
    public AIFunction Create() => AIFunctionFactory.Create(Manage, "manage_memory");

    [Description("Saves or deletes the user's memory. Use only when the user asks for it in this message. Actions: "
        + "set_preference (key max_seconds 15-60, or tone sober|neutral|energetic), forget_preferences, clear_history.")]
    internal ToolResult<string> Manage(
        [Description("set_preference, forget_preferences or clear_history")] string action,
        [Description("Only for set_preference: max_seconds or tone")] string? key = null,
        [Description("Only for set_preference")] string? value = null)
    {
        switch (action)
        {
            case "set_preference":
                if (!Preferences.AsksToRemember(turn.Text))
                    return Fail("not_requested", "Utilizatorul nu a cerut să fie reținut ceva în acest mesaj.");
                if (Preferences.Problem(key ?? "", value ?? "") is { } problem) return Fail("invalid_preference", problem);
                // Un număr salvat trebuie să fie scris chiar de utilizator.
                if (key == Preferences.MaxSeconds && !Regex.IsMatch(turn.Text, $@"(?<!\d){value}(?!\d)"))
                    return Fail("not_requested", "Valoarea nu apare în mesajul utilizatorului.");
                store.SetPreference(key!, value!);
                return ToolResult<string>.Ok($"Salvat: {key}={value}");

            case "forget_preferences" or "clear_history":
                if (!Preferences.AsksToDelete(turn.Text))
                    return Fail("not_requested", "Utilizatorul nu a cerut o ștergere în acest mesaj.");
                var history = action == "clear_history";
                if (!confirm(history ? "Șterg istoricul subiectelor și calendarul?" : "Șterg preferințele salvate?"))
                    return Fail("cancelled", "Utilizatorul nu a confirmat. Nu reîncerca.");
                var count = history ? store.ClearHistory() : store.ForgetPreferences();
                return ToolResult<string>.Ok($"Șterse: {count}");

            default:
                return Fail("invalid_action", "Acțiuni: set_preference, forget_preferences, clear_history.");
        }
    }

    private static ToolResult<string> Fail(string code, string message) => ToolResult<string>.Fail(code, message);
}

public sealed class CalendarTool(MemoryStore store, Func<string, bool> chunkExists, Func<DateTimeOffset> now)
{
    public AIFunction Create() => AIFunctionFactory.Create(Save, "save_to_calendar");

    [Description("Records an uploaded video in the content calendar. Works only after an approved upload.")]
    internal ToolResult<string> Save(
        [Description("Video id returned by upload_youtube.")] string videoId,
        [Description("Planned time, ISO 8601 with offset, in the future.")] string scheduledAt,
        [Description("chunkIds used as sources.")] string[] chunkIds)
    {
        if (string.IsNullOrWhiteSpace(videoId) || store.PublishedEquipment(videoId) is not { } equipment)
            return Fail("unknown_video", "Nu există un upload reușit cu acest id.");
        // „O” fără offset ar depinde de fusul PC-ului, deci îl cerem explicit.
        if (!Regex.IsMatch(scheduledAt ?? "", @"(Z|[+-]\d{2}:\d{2})$")
            || !DateTimeOffset.TryParse(scheduledAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) || time <= now())
            return Fail("invalid_time", "scheduledAt este o dată viitoare, ISO 8601, cu fus orar.");
        if (chunkIds is not { Length: > 0 } || !chunkIds.All(c => c is not null && chunkExists(c)))
            return Fail("unknown_source", "Toate chunkId trebuie să existe în corpus.");
        var added = store.AddToCalendar(new CalendarEntry(videoId, equipment,
            time.ToString("O", CultureInfo.InvariantCulture), string.Join(',', chunkIds.Distinct())));
        return ToolResult<string>.Ok(added ? "Adăugat în calendar." : "Era deja în calendar; nu s-a schimbat nimic.");
    }

    private static ToolResult<string> Fail(string code, string message) => ToolResult<string>.Fail(code, message);
}
