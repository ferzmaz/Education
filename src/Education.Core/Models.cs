using System.Text.Json;
using System.Text.Json.Serialization;

namespace Education.Core;

public static class DataJson
{
    public static readonly JsonSerializerOptions Options = new() { Converters = { new JsonStringEnumConverter() } };
    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Options) ?? throw new InvalidDataException("Invalid data");
    public static T Clone<T>(T value) => Read<T>(Write(value));
}
public sealed class RuleException(string code) : Exception(code);
public enum Mode { Initial, Scheduled, Free }
public enum Life { Active, Completed, Cancelled }
public enum Phase { Question, Feedback, Results, Ready }
public enum CardColor { Neutral, Yellow, Red, Green }
public enum Outcome { Correct, Incorrect, DontRemember }
public sealed class Settings
{
    public string Language { get; set; } = "ru";
    public string Theme { get; set; } = "dark";
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public Look? Look { get; set; }
    public bool AutoStart { get; set; }
    public bool TrayExplained { get; set; }
}
public sealed class Folder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public bool Deleted { get; set; }
    public int Revision { get; set; }
    public int Generation { get; set; }
    public long CompletedSessions { get; set; }
    public long? DueAt { get; set; }
    public Guid? DueId { get; set; }
    public bool Paused { get; set; }
}
public sealed class Variant
{
    public string Answer { get; set; } = "";
    public string Notes { get; set; } = "";
}
public sealed class CardText
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public CardLanguages? Languages { get; set; }
    [JsonIgnore] public string QuestionLanguage => Languages?.Question ?? "ru";
    [JsonIgnore] public string AnswerLanguage => Languages?.Answer ?? "en";
    public List<Variant> Variants { get; set; } = [];
    public string Russian { get; set; } = "";
    public string English { get; set; } = "";
    [JsonIgnore] public string Pair => English + " — " + Russian;
}
public sealed class Card
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FolderId { get; set; }
    public bool Deleted { get; set; }
    public int Version { get; set; } = 1;
    public CardText Text { get; set; } = new();
}
public sealed class Session
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FolderId { get; set; }
    public Mode Mode { get; set; }
    public int Generation { get; set; }
    public Guid? DueId { get; set; }
    public Life State { get; set; }
    public long StartedAt { get; set; }
    public long? FinishedAt { get; set; }
    public Phase Phase { get; set; } = Phase.Ready;
    public Guid? RoundId { get; set; }
    public Guid? CurrentCardId { get; set; }
    public Guid QuestionToken { get; set; }
    public Guid? LastAttemptId { get; set; }
    public string Draft { get; set; } = "";
}
public sealed class RoundCard
{
    public Guid CardId { get; set; }
    public int Version { get; set; }
    public CardText Text { get; set; } = new();
    public int Errors { get; set; }
    public int Streak { get; set; }
    public int Attempts { get; set; }
    public CardColor Color { get; set; }
}
public sealed class Round
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SessionId { get; set; }
    public int Number { get; set; }
    public int ContentRevision { get; set; }
    public Life State { get; set; }
    public long StartedAt { get; set; }
    public long? FinishedAt { get; set; }
    public List<RoundCard> Cards { get; set; } = [];
    public List<Guid> Queue { get; set; } = [];
}
public sealed class Attempt
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RoundId { get; set; }
    public Guid CardId { get; set; }
    public Guid Token { get; set; }
    public long At { get; set; }
    public string Answer { get; set; } = "";
    public Outcome Outcome { get; set; }
}
public sealed class Notice
{
    public Guid Id { get; set; }
    public Guid FolderId { get; set; }
    public string State { get; set; } = "Claimed";
    public long At { get; set; }
    public int Attempts { get; set; }
    public long RetryAt { get; set; }
    public string LastError { get; set; } = "";
    public uint PlatformId { get; set; }
}
public sealed class AppState
{
    public int SchemaVersion { get; set; } = 4;
    public List<Workspace> Workspaces { get; set; } = [];
    public List<WorkspaceNode> WorkspaceNodes { get; set; } = [];
    public List<LibraryNode> Library { get; set; } = [];
    public StatisticsState Statistics { get; set; } = new();
    public Settings Settings { get; set; } = new();
    public List<Folder> Folders { get; set; } = [];
    public List<Card> Cards { get; set; } = [];
    public List<Session> Sessions { get; set; } = [];
    public List<Round> Rounds { get; set; } = [];
    public List<Attempt> Attempts { get; set; } = [];
    public List<Notice> Notices { get; set; } = [];
}
