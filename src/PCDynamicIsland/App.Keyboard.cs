using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;

namespace PCDynamicIsland;

/// <summary>Verification codes from notifications, and text typed on the wrong keyboard layout put right (Ctrl+Alt+K).</summary>
public sealed partial class App
{
    // ------------------------------------------------------------------ one-time codes
    /// <summary>A notification with a code: a card with the code big and a Copy button (it stays 25 seconds).</summary>
    private void ShowCode(NotificationPosted n, string code, string iconKey)
    {
        Play(Cue.Pop);
        _mgr.Submit(CodeCard(n, code, iconKey));
    }

    private IslandRequest CodeCard(NotificationPosted n, string code, string iconKey)
    {
        string shown = code.Length == 6 ? code[..3] + " " + code[3..] : code;
        return new IslandRequest(IslandKind.Clipboard, 3, "otp:" + code, 25, shown, $"Code from {n.Source}" + (n.Title.Length > 0 && n.Title != n.Source ? " · " + n.Title : ""),
            Glyph: "", IconKey: iconKey, Action1: "Copy code", OnAction1: () => CopyQuietly(code, "Code copied", "Paste it with Ctrl+V"),
            Tint: Color.FromRgb(0x34, 0xD3, 0x99));
    }

    /// <summary>Puts text on the clipboard without a "copied" card and outside Windows' clipboard history (codes are private).</summary>
    private void CopyQuietly(string text, string title, string sub)
    {
        try
        {
            _clip.Suppress(TimeSpan.FromSeconds(1.5));
            var d = new DataObject();
            d.SetText(text);
            d.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[4]));
            Clipboard.SetDataObject(d, true);
            Glance(title, sub, "");
        }
        catch (Exception ex) { Logger.Error("Copy failed", ex); }
    }

    private void Glance(string title, string sub, string glyph) =>
        _mgr.Show(new IslandRequest(IslandKind.Notification, 2, "glance:" + title + DateTime.Now.Ticks, 2.5, title, sub, Glyph: glyph, Shape: IslandShape.Mini), false);

    // ------------------------------------------------------------------ wrong keyboard layout
    private bool _fixing;

    /// <summary>
    /// Ctrl+Alt+K: copies the selected text, turns it into the other layout (English keys -> Arabic, or Arabic -> English; Arabic digits
    /// -> 0-9), pastes it over the selection, switches the keyboard to that language so you can carry on typing, and puts your clipboard
    /// back as it was.
    /// </summary>
    private async void FixLayout()
    {
        if (_fixing || !_s.LayoutFixHotkey) return;
        _fixing = true;
        try
        {
            // the hotkey's own Ctrl / Alt must be up first, or the copy would arrive as Ctrl+Alt+C
            for (int i = 0; i < 60 && ModifiersDown(); i++) await Task.Delay(15);
            var backup = BackupClipboard();
            uint seq = GetClipboardSequenceNumber();
            _clip.Suppress(TimeSpan.FromSeconds(3));
            Combo(0x43);                                   // Ctrl+C
            string? sel = null;
            for (int i = 0; i < 30; i++)
            {
                await Task.Delay(20);
                if (GetClipboardSequenceNumber() == seq) continue;
                await Task.Delay(30);
                try { if (Clipboard.ContainsText()) sel = Clipboard.GetText(); } catch { }
                break;
            }
            if (string.IsNullOrEmpty(sel)) { Restore(backup); Glance("Select the text first", "Then press Ctrl+Alt+K", ""); return; }
            var (fixedText, toArabic) = LayoutFix.Convert(sel);
            if (fixedText == sel) { Restore(backup); Glance("Nothing to fix", "It's already in the right layout", ""); return; }

            var d = new DataObject();
            d.SetText(fixedText);
            d.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[4]));
            Clipboard.SetDataObject(d, true);
            Combo(0x56);                                   // Ctrl+V
            await Task.Delay(350);
            Restore(backup);
            SwitchLayout(toArabic);
            Glance(toArabic ? "Fixed · عربي" : "Fixed · English", Formatters.Truncate(fixedText, 40), "");
            Logger.Info($"Layout fix: {sel.Length} characters to {(toArabic ? "Arabic" : "English")}");
        }
        catch (Exception ex) { Logger.Error("Layout fix failed", ex); }
        finally { _fixing = false; }
    }

    /// <summary>Everything that was on the clipboard (text, pictures, files), copied out so it can be put back.</summary>
    private static DataObject? BackupClipboard()
    {
        try
        {
            var src = Clipboard.GetDataObject();
            if (src == null) return null;
            var copy = new DataObject();
            foreach (var f in src.GetFormats(false))
            {
                try { if (src.GetData(f, false) is { } v) copy.SetData(f, v, false); } catch { }
            }
            return copy.GetFormats(false).Length > 0 ? copy : null;
        }
        catch { return null; }
    }

    private void Restore(DataObject? backup)
    {
        try
        {
            _clip.Suppress(TimeSpan.FromSeconds(1.5));
            if (backup != null) Clipboard.SetDataObject(backup, true);
        }
        catch (Exception ex) { Logger.Info("Clipboard restore: " + ex.GetType().Name); }
    }

    private static bool ModifiersDown() =>
        new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C, 0x4B }.Any(vk => (GetAsyncKeyState(vk) & 0x8000) != 0);

    private static void Combo(byte vk)
    {
        keybd_event(0x11, 0, 0, UIntPtr.Zero);
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        keybd_event(vk, 0, 2, UIntPtr.Zero);
        keybd_event(0x11, 0, 2, UIntPtr.Zero);
    }

    /// <summary>The window in front switches to the Arabic or English keyboard (when that layout is installed).</summary>
    private static void SwitchLayout(bool toArabic)
    {
        try
        {
            int n = GetKeyboardLayoutList(0, null);
            if (n <= 0) return;
            var list = new IntPtr[n];
            GetKeyboardLayoutList(n, list);
            int want = toArabic ? 0x01 : 0x09;                 // primary language: Arabic / English
            var hkl = list.FirstOrDefault(h => (h.ToInt64() & 0x3FF) == want);
            if (hkl != IntPtr.Zero) PostMessage(NativeMethods.GetForegroundWindow(), 0x0050 /*WM_INPUTLANGCHANGEREQUEST*/, IntPtr.Zero, hkl);
        }
        catch { }
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern int GetKeyboardLayoutList(int n, IntPtr[]? list);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
}
