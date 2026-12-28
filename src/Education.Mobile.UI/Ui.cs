using System.Globalization;
using Education.Core;
using Microsoft.AspNetCore.Components;

namespace Education.Mobile.UI;

// What the screens need from the phone itself.
public interface IPhone
{
    string Version { get; }
    Updater? Updates { get; }
    Task LookForUpdate(bool now = false);
    bool CanInstall { get; }
    void AllowInstall();
    void Install(string file);
    void OpenPage(string address);
    Task<string?> Scan(string hint);
    Task<string?> SignIn(); // The address of the Google account, null when cancelled.
    Task SignOut();
    Task ShareFile(string path, string title);
    Task<string?> PickBackup();
    Task Copy(string text);
    (bool Allowed, bool Battery) Reminders();
    Task<bool> AskReminders();
    void OpenReminderSettings();
    void OpenBatterySettings();
    void TestReminder(string title, string text);
    void DueChanged();
    void ShowBars(string background, bool dark);
    void Leave();
    void Log(Exception ex);
}

public sealed record Place(string Screen, Guid? Id = null);
public sealed record MenuItem(string Text, string Icon, Func<Task> Action, bool Danger = false, bool Selected = false);
public sealed class Sheet(Type type, Dictionary<string, object?> parameters, bool full)
{
    public readonly Guid Id = Guid.NewGuid(); public Type Type => type; public Dictionary<string, object?> Parameters => parameters; public bool Full => full;
    public bool Closing; public readonly TaskCompletionSource<object?> Result = new(); public Func<Task<bool>>? CanClose;
}

// Navigation, texts and actions shared by all screens.
public sealed class Ui(Database data, Engine engine, IPhone phone, SyncAgent sync)
{
    public Engine E => engine; public Database Data => data; public IPhone Phone => phone; public SyncAgent Sync => sync;
    public event Action? Changed;
    public bool English => E.State.Settings.Language == "en";
    public string T(string ru, string en) => English ? en : ru;
    public CultureInfo Culture => CultureInfo.GetCultureInfo(English ? "en-GB" : "ru-RU");
    public void Refresh() => Changed?.Invoke();
    public string ErrorText(Exception ex) => ex is RuleException ? Errors.Get(ex.Message, E.State.Settings.Language) : ex is CloudException cloud ? Errors.Get("Cloud" + cloud.Kind, E.State.Settings.Language) : ex is UpdateException update ? Errors.Get("Update" + update.Kind, E.State.Settings.Language) : T("Не удалось завершить действие. Подробности: ", "The operation could not be completed. Details: ") + ex.Message;
    public async Task Run(Func<Task> action) { try { await action(); } catch (Exception ex) { if (ex is not RuleException) phone.Log(ex); await Info(T("Не удалось выполнить действие", "Action failed"), ErrorText(ex)); } }
    public Task Run(Action action) => Run(() => { action(); return Task.CompletedTask; });

    // ---- a new version ----
    public bool Updating { get; private set; } private string? consent;
    public Task UpdatePressed() { string? given = consent; consent = null; return Update(given); }
    // agreed: the version whose button was pressed, no second question for it. Without it the question always comes.
    public Task Update(string? agreed = null) => Run(async () =>
    {
        if (Updating) return; if (phone.Updates is { Available: null }) await phone.LookForUpdate(true);
        if (phone.Updates?.Available is not { } info) { if (phone.Updates?.State is UpdateState.Offline or UpdateState.Failed) throw new UpdateException("Network"); return; }
        if (!AppVersion.Official) { phone.OpenPage(UpdateFeed.Page); return; }
        if (agreed != info.Version && !await Ask(T("Обновить Education до ", "Update Education to ") + info.Version + "?", T(info.Ru, info.En) + "\n\n" + T("Слова, статистика и расписание сохранятся, перед обновлением будет сделана копия.", "Your words, statistics and schedule stay; a backup is made first."), T("Обновить", "Update"))) return;
        if (!phone.CanInstall)
        {
            consent = info.Version;
            if (await Ask(T("Разрешите обновления", "Allow updates"), T("Android один раз спросит, можно ли Education устанавливать обновления. Включите переключатель, вернитесь сюда и снова нажмите «Обновить».", "Android asks once whether Education may install updates. Turn the switch on, come back here and press Update again."), T("Открыть настройки", "Open settings"))) phone.AllowInstall(); return;
        }
        if (Updating) return; Updating = true; Refresh();
        try { string file = await phone.Updates.Download(info); await Flush(); data.AutoBackup(); phone.Install(file); } finally { Updating = false; Refresh(); }
    });

    // ---- places ----
    private readonly List<Place> stack = [new("spaces")];
    public Place Now => stack[^1]; public bool Backwards { get; private set; } public int Step { get; private set; } public bool Open { get; private set; } public bool Drawer { get; private set; }
    public string FolderTab = "cards"; public bool CanBack => stack.Count > 1;
    public Func<Task>? Leaving; // Saves a half-typed answer.
    public async Task Go(string screen, Guid? id = null)
    {
        await Flush(); Drawer = false; var next = new Place(screen, id); if (Now == next) { Refresh(); return; }
        int known = stack.IndexOf(next); Backwards = known >= 0; if (known >= 0) stack.RemoveRange(known + 1, stack.Count - known - 1); else stack.Add(next); if (screen == "folder" && !Backwards) FolderTab = "cards"; Step++; Refresh();
    }
    public async Task Tab(string screen) { await Flush(); Drawer = false; var order = new[] { "home", "statistics", "sync", "settings" }; int from = Array.IndexOf(order, Section), to = Array.IndexOf(order, screen); if (Now.Screen == screen) { Refresh(); return; } Backwards = to < from; stack.Clear(); stack.Add(new("spaces")); stack.Add(new("home")); if (screen != "home") stack.Add(new(screen)); Step++; Refresh(); }
    public string Section => Now.Screen is "statistics" or "sync" or "settings" ? Now.Screen : "home";
    public async Task Enter(Guid workspace) { await Flush(); E.SelectWorkspace(workspace); Open = true; ResetStatistics(); FolderTab = "cards"; stack.Clear(); stack.Add(new("spaces")); stack.Add(new("home")); Backwards = false; Step++; Refresh(); }
    public async Task Spaces() { await Flush(); Drawer = false; Open = false; stack.Clear(); stack.Add(new("spaces")); Backwards = true; Step++; Refresh(); }
    public async Task OpenFolder(Guid folder)
    {
        if (!E.State.Folders.Any(f => f.Id == folder && !f.Deleted)) { await Spaces(); return; }
        await Enter(E.WorkspaceForNode(folder)); foreach (var topic in E.Ancestors(folder)) stack.Add(new("topic", topic.Id)); stack.Add(new("folder", folder)); Step++; Refresh();
    }
    public async Task Node(Guid id) { var n = E.Node(id); await Flush(); Drawer = false; var path = new List<Place> { new("spaces"), new("home") }; path.AddRange(E.Ancestors(id).Select(a => new Place("topic", a.Id))); path.Add(new(n.Kind == LibraryKind.Topic ? "topic" : "folder", id)); if (path.SequenceEqual(stack)) { Refresh(); return; } Backwards = path.Count < stack.Count; if (n.Kind == LibraryKind.Folder) FolderTab = "cards"; stack.Clear(); stack.AddRange(path); Step++; Refresh(); }
    public async Task Up() { if (E.Node(Now.Id!.Value).ParentId is Guid parent) await Node(parent); else await Tab("home"); }
    public string? Link; // A pairing link opened with the phone's own camera. The page asks before using it.
    public async Task OpenLink(string link) { if (SyncWire.ReadLink(link) == null) return; Link = link; await Go("sync"); Refresh(); }
    public void ShowDrawer(bool open) { Drawer = open; Refresh(); }
    private async Task Flush() { if (Leaving != null) await Leaving(); }
    // The Android back button. False: nothing left to close.
    public async Task<bool> Back()
    {
        if (Sheets.LastOrDefault(s => !s.Closing) is { } sheet) { await Close(sheet, null); return true; }
        if (Drawer) { ShowDrawer(false); return true; } if (stack.Count < 2) return false; await Flush(); stack.RemoveAt(stack.Count - 1); Backwards = true; if (Now.Screen == "spaces") Open = false; Step++; Refresh(); return true;
    }
    // Data came from the computer: the place on the screen may no longer exist.
    public async Task Settle()
    {
        if (Open && !E.State.Workspaces.Any(w => w.Id == E.CurrentWorkspaceId)) { await Spaces(); return; } int before = stack.Count;
        bool Exists(Place p) => p.Screen switch { "topic" or "folder" => E.State.Library.Any(n => n.Id == p.Id && !n.Deleted), "study" => E.State.Sessions.Any(s => s.Id == p.Id && s.State == Life.Active), _ => true };
        int broken = stack.FindIndex(p => !Exists(p)); if (broken > 0) stack.RemoveRange(broken, stack.Count - broken); if (stack.Count != before) { Backwards = true; Step++; } Refresh();
    }

    // ---- sheets ----
    public List<Sheet> Sheets { get; } = [];
    public async Task<object?> Show<TPart>(Dictionary<string, object?>? parameters = null, bool full = false) where TPart : IComponent { var sheet = new Sheet(typeof(TPart), parameters ?? [], full); Sheets.Add(sheet); Refresh(); return await sheet.Result.Task; }
    public async Task Close(Sheet sheet, object? result) { if (sheet.Closing || result == null && sheet.CanClose != null && !await sheet.CanClose()) return; sheet.Closing = true; Refresh(); await Task.Delay(190); Sheets.Remove(sheet); Refresh(); sheet.Result.TrySetResult(result); }
    public Task Info(string title, string message) => Show<Shared.ConfirmSheet>(new() { ["Title"] = title, ["Message"] = message });
    public async Task<bool> Ask(string title, string message, string? ok = null, bool danger = false) => await Show<Shared.ConfirmSheet>(new() { ["Title"] = title, ["Message"] = message, ["Ok"] = ok ?? T("Продолжить", "Continue"), ["Cancel"] = true, ["Danger"] = danger }) is true;
    public async Task<string?> Prompt(string title, string initial = "") => await Show<Shared.PromptSheet>(new() { ["Title"] = title, ["Initial"] = initial }) as string;
    public async Task Menu(string title, params MenuItem[] items) { if (await Show<Shared.MenuSheet>(new() { ["Title"] = title, ["Items"] = items }) is MenuItem chosen) await Run(chosen.Action); }
    public string Toast { get; private set; } = ""; private int toastNumber;
    public async void Say(string text) { Toast = text; int mine = ++toastNumber; Refresh(); await Task.Delay(2600); if (mine == toastNumber) { Toast = ""; Refresh(); } }

    // ---- texts, the same as on the computer ----
    public string WorkspaceTitle(Workspace w) => w.Id == Workspace.LegacyId && w.Name == "Английский" ? T("Английский", "English") : w.Name;
    public string Language(string code) => StudyLanguages.Name(code, E.State.Settings.Language);
    public string LocalTime(long time) => DateTimeOffset.FromUnixTimeMilliseconds(time).ToLocalTime().ToString("dd.MM.yyyy HH:mm");
    public string ShortStatus(Folder f) => E.Cards(f.Id).Count == 0 ? T("Пустая папка", "Empty folder") : f.DueAt == null ? T("Нужно первичное занятие", "Initial session needed") : f.DueAt <= E.Now ? T("Пора повторить", "Due for review") : T("Следующее: ", "Next: ") + LocalTime(f.DueAt.Value);
    public bool IsDue(Folder f) => f.DueAt <= E.Now;
    public List<string> StatusNotes(Folder f)
    {
        var notes = new List<string>(); if (f.Paused) notes.Add(T("Напоминания приостановлены", "Reminders paused")); if (E.Active(f.Id, false) is { } s) notes.Add(E.CanFinish(s) ? T("Круг пройден. Завершите занятие, чтобы запустить следующий интервал.", "Round complete. Finish the session to start the next interval.") : T("Сохранено плановое занятие", "Scheduled session saved"));
        if (E.Active(f.Id, true) != null) notes.Add(T("Сохранена свободная тренировка", "Free practice saved")); return notes;
    }
    public string IntervalText(TimeSpan i) => i.TotalDays >= 1 ? T($"{i.TotalDays:0} дн.", $"{i.TotalDays:0} days") : i.TotalHours >= 1 ? T($"{i.TotalHours:0} ч.", $"{i.TotalHours:0} hours") : T($"{i.TotalMinutes:0} мин.", $"{i.TotalMinutes:0} minutes");
    public string Interval(Guid folder) => IntervalText(E.NextInterval(folder));
    public string ModeText(Mode mode) => mode switch { Mode.Free => T("Свободная тренировка", "Free practice"), Mode.Initial => T("Первичное занятие", "Initial session"), _ => T("Повторение по расписанию", "Scheduled review") };
    public string LifeText(Life life) => life switch { Life.Completed => T("Завершён", "Completed"), Life.Cancelled => T("Отменён · ответы сохранены", "Cancelled · answers retained"), _ => T("Не завершён", "Unfinished") };
    public string ColorText(CardColor c) => c switch { CardColor.Green => T("Зелёная · пройдена в этом круге", "Green · complete in this round"), CardColor.Yellow => T("Жёлтая · нужен один правильный ответ", "Yellow · one correct answer needed"), CardColor.Red => T("Красная · нужны два успеха подряд на эту карточку", "Red · two consecutive successes on this card"), _ => T("Ещё не отвечали", "Not answered yet") };
    public string FolderLabel(Guid id) { string path = E.NodePath(id); var same = E.WorkspaceFolders.Where(f => E.NodePath(f.Id) == path).ToList(); return same.Count > 1 ? path + " · " + (same.FindIndex(f => f.Id == id) + 1) : path; }
    public string Mastered(Mastery m, bool folder = false) => m switch { Mastery.Learned => folder ? T("Выучена", "Learned") : T("Выучено", "Learned"), Mastery.Refresh => T("Нужно освежить", "Needs review"), _ => T("Изучается", "Learning") };
    public string Series(MasteryProgress p) => p.AchievedInCycle ? "—" : $"{p.Streak}/2";

    // ---- actions, the same rules and questions as on the computer ----
    public void Done() { phone.DueChanged(); Refresh(); Nudge?.Invoke(); }
    public Action? Nudge; // Asks for an exchange soon.
    public async Task<bool> ConfirmChange(Guid folder, string lead = "")
    {
        string message = lead;
        if (E.HasActiveRounds(folder)) message += "\n\n" + T("В этой папке есть незавершённый круг. Изменение отменит незавершённые круги обоих режимов; ответы останутся в истории. Добавление слов также сбросит расписание и занятия.", "This folder has an unfinished round. Changes cancel unfinished rounds in both modes; answers remain in history. Adding words also resets the schedule and sessions.");
        else if (E.Folder(folder).DueAt != null) message += "\n\n" + T("Добавление новых карточек сбросит расписание. Исправления и удаление части набора сохраняют его.", "Adding new cards resets the schedule. Corrections and partial deletion preserve it.");
        return string.IsNullOrWhiteSpace(message) || await Ask(T("Изменить набор?", "Change cards?"), message.Trim());
    }
    public async Task EditCard(Guid folder, Card? card)
    {
        int version = card?.Version ?? 0;
        while (await Show<Shared.CardSheet>(new() { ["Initial"] = card?.Text }, true) is ValueTuple<CardText, bool> edited)
        {
            var (text, another) = edited;
            if (!E.State.Folders.Any(f => f.Id == folder && !f.Deleted)) { await Info(T("Папка удалена", "The folder was deleted"), T("Её удалили на компьютере, пока форма была открыта.", "It was deleted on the computer while the form was open.")); return; }
            if (E.Cards(folder).Any(c => c.Id != card?.Id && CardFormat.DuplicateKey(c.Text) == CardFormat.DuplicateKey(text)) && !await Ask(T("Совпадение", "Duplicate"), T("Такая карточка уже есть. Сохранить отдельно?", "This card already exists. Save it separately?"))) return;
            if (!await ConfirmChange(folder, T("Сохранить изменение карточек?", "Save card changes?"))) return;
            // The computer may have changed the card while the form or a question was open. Asked last and again until nothing moved.
            while (card != null && E.State.Cards.FirstOrDefault(c => c.Id == card.Id) is var now && (now == null || now.Deleted || now.Version != version))
            {
                if (now == null || now.Deleted) { await Info(T("Карточка удалена", "The card was deleted"), T("Её удалили на компьютере, пока форма была открыта.", "It was deleted on the computer while the form was open.")); return; }
                version = now.Version; if (!await Ask(T("Карточка изменилась", "The card has changed"), T("На компьютере её уже исправили: ", "It was already corrected on the computer: ") + CardFormat.DisplayPair(now.Text) + "\n\n" + T("Заменить вашей версией?", "Replace it with your version?"))) return;
            }
            if (card == null) E.AddCards(folder, [text], true); else E.EditCard(card.Id, text); Done(); if (!another) return;
        }
    }
    public async Task Import(Guid folder)
    {
        if (await Show<Shared.ImportSheet>(new() { ["Existing"] = E.Cards(folder).Select(c => c.Text).ToList() }, true) is not List<CardText> { Count: > 0 } list) return;
        if (!await ConfirmChange(folder, T($"Добавить карточек: {list.Count}? Расписание начнётся заново после первичного занятия.", $"Add {list.Count} cards? The schedule restarts after a new initial session."))) return;
        int count = E.AddCards(folder, list, true); Done(); Say(T($"Добавлено карточек: {count}", $"Added {count} cards"));
    }
    public async Task Create(Guid? parent) { if (await Show<Shared.CreateSheet>(new() { ["Parent"] = parent }) is Guid id) { Done(); await Node(id); } }
    public Task NodeMenu(LibraryNode n, bool tree = false, Action? restore = null)
    {
        var items = new List<MenuItem>(); if (tree && n.KeptOpen && restore != null) items.Add(new(T("Вернуть автоматическое раскрытие", "Restore automatic expansion"), "auto", () => { restore(); return Task.CompletedTask; }));
        items.Add(new(T("Переименовать", "Rename"), "edit", async () => { if (await Prompt(T("Название", "Name"), E.NodeName(n)) is { } name) { if (n.Kind == LibraryKind.Topic) E.RenameTopic(n.Id, name); else E.Rename(n.Id, name); Done(); } }));
        items.Add(new(T("Переместить", "Move"), "move", async () => { if (await Show<Shared.MoveSheet>(new() { ["Id"] = n.Id }) is Guid target) { Guid? parent = target == Guid.Empty ? null : target; E.MoveNode(n.Id, parent, E.Children(parent).Count(x => x.Id != n.Id)); Done(); } }));
        if (n.Kind == LibraryKind.Topic) items.Add(new(n.Size == TopicSize.Large ? T("Сделать небольшой", "Make small") : T("Сделать крупной", "Make large"), "size", () => { E.ResizeTopic(n.Id, n.Size == TopicSize.Large ? TopicSize.Small : TopicSize.Large); Done(); return Task.CompletedTask; }));
        else { var f = E.Folder(n.Id); items.Add(new(f.Paused ? T("Включить напоминания", "Resume reminders") : T("Пауза напоминаний", "Pause reminders"), "bell", () => { E.Pause(f.Id, !f.Paused); Done(); return Task.CompletedTask; })); }
        items.Add(new(n.Kind == LibraryKind.Topic ? T("Удалить тему", "Delete topic") : T("Удалить папку", "Delete folder"), "trash", () => Delete(n), true)); return Menu(E.NodeName(n), [.. items]);
    }
    private async Task Delete(LibraryNode n)
    {
        bool here = Now.Id == n.Id || Now.Id is Guid at && Now.Screen is "topic" or "folder" && E.Ancestors(Now.Id!.Value).Any(a => a.Id == n.Id); var parent = n.ParentId;
        if (n.Kind == LibraryKind.Folder)
        {
            if (!await Ask(T("Удалить папку?", "Delete folder?"), T($"«{E.NodeName(n)}»: карточек {E.Cards(n.Id).Count}. Сохранится резервная копия.", $"“{E.NodeName(n)}”: {E.Cards(n.Id).Count} cards. A backup will be saved."), T("Удалить", "Delete"), true)) return; E.DeleteFolder(n.Id);
        }
        else
        {
            var inside = E.Descendants(n.Id); int topics = inside.Count(x => x.Kind == LibraryKind.Topic) + 1; var folders = inside.Where(x => x.Kind == LibraryKind.Folder).ToList(); int cards = folders.Sum(f => E.Cards(f.Id).Count); bool? all = null;
            await Menu(E.NodeName(n) + "\n" + T($"Тем: {topics} · папок: {folders.Count} · карточек: {cards}", $"Topics: {topics} · folders: {folders.Count} · cards: {cards}"),
                new(T("Только тему — содержимое поднять выше", "Only the topic — keep contents one level up"), "up", () => { all = false; return Task.CompletedTask; }), new(T("Тему и всё содержимое…", "Topic and all contents…"), "trash", () => { all = true; return Task.CompletedTask; }, true));
            if (all == null || all == true && !await Ask(T("Удалить всё содержимое?", "Delete all contents?"), T($"Будут удалены темы: {topics}, папки: {folders.Count}, карточки: {cards}. История достижений сохранится. Перед удалением создаётся копия.", $"Delete {topics} topics, {folders.Count} folders and {cards} cards? Historical achievements are retained. A backup is saved first."), T("Удалить всё", "Delete all"), true)) return;
            E.DeleteTopic(n.Id, all.Value);
        }
        if (here) { if (parent is Guid p) await Node(p); else await Tab("home"); } Done();
    }
    public async Task Study(Guid folder, bool free) { var id = E.Start(folder, free); Done(); await Go("study", id); }
    public async Task Finish(Session s) { await Flush(); E.Finish(s.Id); if (Now.Screen == "study") await Back(); Done(); Say(s.Mode == Mode.Free ? T("Тренировка сохранена", "Practice saved") : T("Занятие засчитано. ", "Session counted. ") + ShortStatus(E.Folder(s.FolderId))); }

    // ---- statistics filter ----
    public Guid? StatisticsFolder; public bool Registry, Month; public DateOnly Anchor = DateOnly.FromDateTime(DateTime.Now); public Mastery? StatisticsStatus; public string StatisticsSearch = "";
    public void ResetStatistics() { StatisticsFolder = null; Registry = false; StatisticsSearch = ""; StatisticsStatus = null; Anchor = DateOnly.FromDateTime(DateTime.Now); }
    public string Issue(string issue)
    {
        int cut = issue.IndexOf(": ", StringComparison.Ordinal); if (cut >= 0) issue = issue[(cut + 2)..]; if (English) return issue;
        foreach (var (en, ru) in new[] { ("No submissions", "Нет завершённых сдач"), ("No complete round", "Нет полного круга"), ("Missing finish time", "Не сохранено время завершения"), ("Incomplete or inconsistent attempts", "Попытки неполны или противоречивы"), ("Ambiguous first attempt order", "Порядок первых попыток неоднозначен"), ("Version or presence at finish cannot be confirmed", "Версию или наличие карточки на завершение нельзя подтвердить"), ("Current full composition cannot be confirmed", "Полный актуальный состав на завершение нельзя подтвердить"), ("Additions before migration are unknown; exact counting starts at migration", "Прежнее количество добавлений неизвестно; точный отсчёт начат с миграции") }) issue = issue.Replace(en, ru);
        return issue;
    }

    // ---- appearance ----
    public Look Look => E.State.Settings.Look ?? new Look(); public bool Dark => E.State.Settings.Theme == "dark";
    public void ChangeLook(Action<Settings, Look> change) { E.UpdateSettings(s => { var look = DataJson.Clone(s.Look ?? new Look()); change(s, look); s.Look = look; }); ApplyBars(); Refresh(); }
    public LookBoard Board => Dark ? LookCatalog.Pick(LookCatalog.DarkBoards, Look.DarkBoard) : LookCatalog.Pick(LookCatalog.LightBoards, Look.LightBoard);
    public void ApplyBars() => phone.ShowBars(Board.Background, Dark);
    public static string FontName(string key) => key switch { "hand" => "'Caveat','JetBrains Mono NL',sans-serif", "sans" => "'Nunito Sans',sans-serif", "system" => "system-ui,'Segoe UI',sans-serif", _ => "'JetBrains Mono NL',monospace" };
    public string Css()
    {
        var look = Look; var b = Board; var chalk = LookCatalog.Pick(LookCatalog.Chalks, look.Accent); string accent = Dark ? chalk.Dark : chalk.Light; int corner = Math.Max(0, Array.FindIndex(LookCatalog.CornerStyles, c => c.Key == look.Corners)); int Pick(params int[] v) => v[corner];
        string font = LookCatalog.Pick(LookCatalog.Fonts, look.Font).Key; bool hand = LookCatalog.Pick(LookCatalog.HeadingFonts, look.Headings).Key == "hand", glass = LookCatalog.Pick(LookCatalog.TileStyles, look.Tiles).Key == "glass"; double size = Math.Clamp(look.Scale, 80, 150) / 100d * (font == "mono" ? .94 : 1);
        return FormattableString.Invariant($"--bg:{b.Background};--surface:{b.Surface};--line:{b.Line};--muted:{b.Muted};--text:{b.Text};--accent:{accent};--on-accent:{(LookCatalog.Luminance(accent) > .3 ? "#000" : "#fff")};--wash:{LookCatalog.Mix(b.Background, accent, Dark ? .2 : .12)};--raised:{LookCatalog.Mix(b.Background, b.Text, Dark ? .12 : .08)};--good:{(Dark ? "#8CD6A0" : "#2A7A45")};--bad:{(Dark ? "#FF9A8D" : "#B83A2E")};--yellow:{(Dark ? "#F2D06B" : "#8A6500")};--tile:{(glass ? Dark ? "rgba(255,255,255,.07)" : "rgba(255,255,255,.55)" : Dark ? "rgba(255,255,255,.04)" : "rgba(255,255,255,.6)")};--button:{Pick(10, 14, 3)}px;--panel:{Pick(14, 20, 4)}px;--sheet:{Pick(20, 26, 5)}px;--font:{FontName(font)};--display:{FontName(hand ? "hand" : font)};--display-size:{(hand ? 1.28 : 1)};--size:{size:0.###};--caps:{(look.Caps ? "uppercase" : "none")};--track:{(look.Caps ? ".09em" : "0")}");
    }
}

// A part of a screen that draws itself again after every change.
public abstract class UiPart : ComponentBase, IDisposable
{
    [Inject] public Ui U { get; set; } = null!;
    protected Engine E => U.E; protected string T(string ru, string en) => U.T(ru, en);
    protected override void OnInitialized() => U.Changed += Draw;
    private void Draw() => InvokeAsync(StateHasChanged);
    public virtual void Dispose() => U.Changed -= Draw;
}
public abstract class SheetPart : UiPart
{
    [CascadingParameter] public Sheet Sheet { get; set; } = null!;
    protected Task Close(object? result = null) => U.Close(Sheet, result);
}
