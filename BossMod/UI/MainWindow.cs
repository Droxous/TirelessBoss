using BossMod.Autorotation;
using BossMod.Services;
using BossMod.Survival;
using DalaMock.Host.Mediator;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace BossMod.UI;

// the window of the plugin: pages on the left, the fight at the top, the page in the middle
public sealed class MainWindow : UIWindow, IMediatorSubscriber
{
    private sealed record class Page(string Name, FontAwesomeIcon Icon, string Section, Action Draw, Func<bool>? Visible = null);

    private readonly ConfigUI _settings;
    private readonly RotationModuleManager _rotation;
    private readonly BossModuleManager _bossmods;
    private readonly AIHints _hints;
    private readonly List<Page> _pages;
    private readonly DateTime _opened = DateTime.Now;
    private Page _current;
    private bool _scrollUp;
    private Theme.Scope _style;

    public MediatorService MediatorService { get; }

    public MainWindow(ConfigUI settings, RotationModuleManager rotation, BossModuleManager bossmods, AIHints hints, SurvivalGuard guard, DeathRecap recap, ShapeLearner learner, AttackMemory memory, Tuning tuning, WarningSound sound, IMovementOverride movement, Action<string, DateTime> watch, Func<string?> runningOriginal)
        : base("Tireless Boss", false, new(1100, 720), ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        _settings = settings;
        _rotation = rotation;
        _bossmods = bossmods;
        _hints = hints;
        SizeConstraints = new() { MinimumSize = new(720, 460), MaximumSize = new(4000, 4000) };

        var home = new HomePage(rotation, bossmods, guard, runningOriginal, Show);
        var survival = new SurvivalPage(guard, learner, memory, tuning, sound, movement);
        var deaths = new RecapPage(recap, watch);
        var look = new LookPage();
        _pages =
        [
            new("Home", FontAwesomeIcon.Home, "Fight", home.Draw),
            new("Survival", FontAwesomeIcon.ShieldAlt, "Fight", survival.Draw),
            new("Death recap", FontAwesomeIcon.Skull, "Fight", deaths.Draw),
            new("Bosses", FontAwesomeIcon.Dragon, "Set up", settings.DrawBosses),
            new("Rotations", FontAwesomeIcon.SyncAlt, "Set up", settings.DrawPresets),
            new("Combos", FontAwesomeIcon.LayerGroup, "Set up", settings.DrawCombos, () => settings.HasCombos),
            new("Settings", FontAwesomeIcon.Cog, "Plugin", settings.DrawSettings),
            new("Look", FontAwesomeIcon.Palette, "Plugin", look.Draw),
            new("About", FontAwesomeIcon.InfoCircle, "Plugin", settings.DrawAbout),
        ];
        _current = _pages[0];

        MediatorService = Service.Mediator;
        if (Service.Mediator == null)
            return; // unit tests
        MediatorService.Subscribe<OpenSettingsWindow>(this, c =>
        {
            Show(c.Tab);
            OpenAndBringToFront();
        });
        MediatorService.Subscribe<OpenPresetEditor>(this, c =>
        {
            _settings.SelectPreset(c.Name);
            Show("Rotations");
            OpenAndBringToFront();
        });
        MediatorService.Subscribe<ShowConfigNode>(this, c =>
        {
            _settings.OpenConfigNode(c.NodeType);
            Show("Settings");
            OpenAndBringToFront();
        });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            MediatorService?.UnsubscribeAll(this);
            _settings.Dispose();
        }
        base.Dispose(disposing);
    }

    public IEnumerable<string> PageNames => _pages.Select(p => p.Name);

    // also understands the names of the tabs that Boss Mod had
    public void Show(string name)
    {
        name = name switch
        {
            "Supported Bosses" => "Bosses",
            "Autorotation Presets" => "Rotations",
            _ => name
        };
        if (_pages.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is not { } page || page == _current)
            return;
        _current = page;
        _scrollUp = true;
    }

    public override void PreDraw()
    {
        _style = Theme.Push();
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, default(Vector2));
    }

    public override void PostDraw()
    {
        ImGui.PopStyleVar();
        _style.Dispose();
    }

    public override void Draw()
    {
        using var font = Theme.TextFont();
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, default(Vector2));
        var time = (float)(DateTime.Now - _opened).TotalSeconds;
        var area = ImGui.GetContentRegionAvail();
        var rail = Theme.Px(196);
        var bar = Theme.Px(64);
        DrawRail(new(rail, area.Y), time);
        ImGui.SameLine();
        ImGui.BeginGroup();
        DrawBar(new(area.X - rail, bar), time);
        DrawContent(new(area.X - rail, area.Y - bar));
        ImGui.EndGroup();
        ImGui.PopStyleVar();
    }

    private void DrawRail(Vector2 size, float time)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Theme.Page);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 0);
        using (var child = ImRaii.Child("rail", size, false, ImGuiWindowFlags.NoScrollbar))
        {
            if (child)
            {
                var list = ImGui.GetWindowDrawList();
                var origin = ImGui.GetWindowPos();
                Trail.Logo(list, origin + Theme.Px(34, 33), Theme.Px(16), time);
                using (Theme.StrongFont())
                    list.AddText(origin + new Vector2(Theme.Px(60), Theme.Px(33) - ImGui.GetTextLineHeight() * 0.5f), Theme.Text, "Tireless Boss");
                ImGui.SetCursorPosY(Theme.Px(66));

                var section = "";
                foreach (var page in _pages)
                {
                    if (page.Visible?.Invoke() == false)
                        continue;
                    if (page.Section != section)
                    {
                        section = page.Section;
                        ImGui.Dummy(Theme.Px(0, 10));
                        ImGui.SetCursorPosX(Theme.Px(18));
                        Widgets.Text(section, Theme.TextFaint);
                        ImGui.Dummy(Theme.Px(0, 4));
                    }
                    DrawRailItem(list, page, size.X);
                }

                var version = $"Version {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}";
                list.AddText(origin + new Vector2(Theme.Px(18), size.Y - Theme.Px(28)), Theme.TextFaint, version);
            }
        }
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
    }

    private void DrawRailItem(ImDrawListPtr list, Page page, float width)
    {
        var height = Theme.Px(34);
        ImGui.SetCursorPosX(Theme.Px(8));
        var origin = ImGui.GetCursorScreenPos();
        var size = new Vector2(width - Theme.Px(16), height);
        if (ImGui.InvisibleButton(page.Name, size))
            Show(page.Name);
        var active = page == _current;
        var accent = Theme.Current;
        if (active || ImGui.IsItemHovered())
            list.AddRectFilled(origin, origin + size, active ? accent.Soft : Theme.Window, Theme.Px(7));
        var color = active ? accent.Main : Theme.TextMuted;
        Theme.IconAt(list, page.Icon, origin + new Vector2(Theme.Px(20), height * 0.5f), color);
        list.AddText(origin + new Vector2(Theme.Px(38), (height - ImGui.GetTextLineHeight()) * 0.5f), active ? Theme.Text : Theme.TextSoft, page.Name);
        ImGui.Dummy(Theme.Px(0, 2));
    }

    private void DrawBar(Vector2 size, float time)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Theme.Bar);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 0);
        using (var child = ImRaii.Child("bar", size, false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            if (child)
            {
                var list = ImGui.GetWindowDrawList();
                var origin = ImGui.GetWindowPos();
                var stopped = _rotation.IsForceDisabled;
                var buttonWidth = Theme.Px(110);
                var module = _bossmods.ActiveModule;
                var fighting = module?.StateMachine.ActiveState != null;
                var name = fighting ? module!.PrimaryActor.Name : "";
                var left = origin.X + Theme.Px(24);

                if (name.Length > 0)
                {
                    using (Theme.StrongFont())
                    {
                        list.AddText(new(left, origin.Y + (size.Y - ImGui.GetTextLineHeight()) * 0.5f), Theme.Text, name);
                        left += Math.Min(ImGui.CalcTextSize(name).X, size.X * 0.25f) + Theme.Px(28);
                    }
                }

                var stops = Trail.Collect(fighting ? module : null, _hints, _bossmods.WorldState.CurrentTime);
                if (fighting || stops.Count > 0)
                {
                    var y = origin.Y + Theme.Px(24);
                    Trail.Draw(list, new(left, y), new(origin.X + size.X - buttonWidth - Theme.Px(48), y), stops, time);
                }
                else
                {
                    var text = _rotation.WorldState.Party.Player() == null ? "Not logged in" : _rotation.WorldState.Party.Player()!.InCombat ? "In combat, no module for this fight" : "Ready for the next fight";
                    list.AddText(new(left, origin.Y + (size.Y - ImGui.GetTextLineHeight()) * 0.5f), Theme.TextMuted, text);
                }

                // the emergency brake: no automatic attacks or movement until it is released again
                ImGui.SetCursorPos(new(size.X - buttonWidth - Theme.Px(16), (size.Y - Theme.Px(34)) * 0.5f));
                if (Widgets.Button(stopped ? "Resume" : "Stop", primary: stopped, icon: stopped ? FontAwesomeIcon.Play : FontAwesomeIcon.Stop, danger: !stopped, width: buttonWidth))
                {
                    if (stopped)
                        _rotation.Clear();
                    else
                        _rotation.SetForceDisabled();
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(stopped ? "Rotations may run again" : "Stops every rotation and all movement that belongs to one");
            }
        }
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
    }

    private void DrawContent(Vector2 size)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Theme.Px(24, 20));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Theme.Px(8, 8));
        using (var child = ImRaii.Child($"page-{_current.Name}", size, false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (child)
            {
                if (_scrollUp)
                    ImGui.SetScrollY(0);
                _scrollUp = false;
                _current.Draw();
            }
        }
        ImGui.PopStyleVar(2);
    }
}
