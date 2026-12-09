using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Media;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;
using PCDynamicIsland.Views;

namespace PCDynamicIsland;

/// <summary>Claude Code tells the island when it finished or needs you, and the island tells you, unless you're already looking.</summary>
public sealed partial class App
{
    private static string ClaudeSettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);

    private void InitClaude()
    {
        SettingsWindow.ClaudeStatus = () => ClaudeHooks.Connected(ReadText(ClaudeSettingsPath)) ? "متوصل: الجزيرة هتقولك لما Claude Code يخلص أو يستناك." : "مش متوصل.";
        SettingsWindow.ClaudeConnect = () => ChangeClaudeHooks(true);
        SettingsWindow.ClaudeDisconnect = () => ChangeClaudeHooks(false);
    }

    /// <summary>Adds or removes the island's hooks (only from the buttons in Settings). A copy of the file as it was is kept beside it.</summary>
    private string ChangeClaudeHooks(bool connect)
    {
        try
        {
            string path = ClaudeSettingsPath;
            string? before = File.Exists(path) ? File.ReadAllText(path) : null;
            string exe = Environment.ProcessPath ?? "";
            if (connect && exe.Length == 0) return "مقدرتش أعرف مكان البرنامج.";
            string? after = connect ? ClaudeHooks.Connect(before, exe) : ClaudeHooks.Disconnect(before);
            if (after == null) return "ملف إعدادات Claude Code فيه حاجة مش قادر أقراها، فسبته زي ما هو.";
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (before != null) File.WriteAllText(path + ".before-island", before);
            File.WriteAllText(path, after);
            Logger.Info(connect ? "Claude Code hooks added" : "Claude Code hooks removed");
            return connect ? "اتوصل. اقفل جلسات Claude Code المفتوحة وافتحها تاني عشان تبدأ." : "اتفصل.";
        }
        catch (Exception ex) { Logger.Info("Claude hooks: " + ex.GetType().Name); return "مقدرتش أكتب في الملف."; }
    }

    private void OnClaude(string[] p)
    {
        // CLAUDE <event> <kind> <project> <session> <message>
        if (p.Length < 5) return;
        var note = new ClaudeNote(p[1], p[2], p[3], p.Length > 5 ? p[5] : "", p[4]);
        bool looking = LookingAtClaude();
        Logger.Info($"Claude Code: {note.Event} {note.Kind}{(looking ? " (you're looking at it)" : "")}");
        if (_studio || looking) return;
        var card = ClaudeCard(note);
        _mgr.Submit(card);
        Play(note.Waiting ? Cue.Reminder : Cue.Pop);
        _island.Glow(Color.FromRgb(0xD9, 0x8C, 0x5F), note.Waiting ? GlowKind.Breathe : GlowKind.Sweep);
        if (_games.Current != null)
        {
            if (BarOn) _bar!.Flash(new GameBarFlash("✳", note.Waiting ? "Claude مستني موافقتك" : "Claude خلص", GameBarLogic.Good, 8));
            else AlertOverGame(card);
        }
    }

    private IslandRequest ClaudeCard(ClaudeNote n)
    {
        string title = !n.Waiting ? "Claude خلص" : n.Kind == "permission_prompt" ? "Claude مستني موافقتك" : "Claude محتاجك";
        return new IslandRequest(IslandKind.Clipboard, n.Waiting ? 3 : 2, $"claude:{n.Event}:{n.Session}", n.Waiting ? 30 : 14, title,
            n.Project.Length > 0 ? n.Project : "Claude Code", Glyph: n.Waiting ? "" : "", Body: n.Message, Rtl: true,
            Tint: Color.FromRgb(0xD9, 0x8C, 0x5F), Action1: "افتحه", OnAction1: OpenClaude, Motion: n.Waiting ? "swing" : "");
    }

    /// <summary>The Claude app or a terminal is in front: you can see it yourself.</summary>
    private static bool LookingAtClaude()
    {
        NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out uint pid);
        return AppThemes.Normalize(ScreenProbe.ProcessName(pid)) is "claude" or "windowsterminal" or "wt" or "powershell" or "pwsh" or "cmd";
    }

    private void OpenClaude()
    {
        try
        {
            foreach (var name in new[] { "claude", "WindowsTerminal" })
            {
                var processes = Process.GetProcessesByName(name);
                try
                {
                    var window = processes.Select(x => x.MainWindowHandle).FirstOrDefault(h => h != IntPtr.Zero);
                    if (window == IntPtr.Zero) continue;
                    if (IsIconic(window)) ShowWindowAsync(window, 9);       // restore
                    SetForegroundWindow(window);
                    break;
                }
                finally { foreach (var x in processes) x.Dispose(); }
            }
        }
        catch (Exception ex) { Logger.Info("Open Claude: " + ex.GetType().Name); }
        _mgr.Show(null, false);
        _island.Collapse();
    }

    /// <summary><c>--widget claude-demo</c> / <c>claude-wait-demo</c>.</summary>
    private void DemoClaude(bool waiting) => _mgr.Show(ClaudeCard(waiting
        ? new ClaudeNote("Notification", "permission_prompt", "PCDynamicIsland", "Claude needs your permission to use Bash", "demo")
        : new ClaudeNote("Stop", "", "PCDynamicIsland", "العشرة اتبنوا واتنشروا في v1.7.47 ومتسطبين على جهازك.", "demo")), false);
}
