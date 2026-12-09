using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Clipboard preview. Uses the Windows clipboard-change notification (AddClipboardFormatListener on a message-only window: no polling).
/// Privacy: text is held IN MEMORY ONLY (cleared after 60 s and when the module is switched off), never written to disk or logs;
/// data flagged by password managers / Windows ("ExcludeClipboardContentFromMonitorProcessing", CanIncludeInClipboardHistory = 0)
/// is ignored, and text that looks like a password, token, private key or card number (ClipboardClassifier) is never shown.
/// Must be created on the UI (STA) thread.
/// </summary>
public sealed class ClipboardModule : IIslandModule
{
    public string Name => "Clipboard preview";
    private IslandContext _ctx = null!;
    private HwndSource? _src;
    private DispatcherTimer _debounce = null!, _expire = null!;
    private DateTime _ignoreUntil;
    private int _retries;
    private string? _latest;

    /// <summary>Last shown (non-sensitive) text, or null. Memory only.</summary>
    public string? Latest => _latest;

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _debounce.Tick += (_, _) => { _debounce.Stop(); Read(); };
        _expire = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _expire.Tick += (_, _) => { _expire.Stop(); _latest = null; };
        ctx.Settings.Changed += Apply;
        Apply();
    }

    private void Apply()
    {
        bool want = _ctx.Settings.ClipboardPreview || _ctx.Settings.SmartClipboard || _ctx.Settings.LinkCheck;
        if (want && _src == null) Attach();
        else if (!want && _src != null) Detach();
    }

    private void Attach()
    {
        try
        {
            var p = new HwndSourceParameters("PCDynamicIsland.Clipboard") { ParentWindow = new IntPtr(-3) /*HWND_MESSAGE*/, Width = 0, Height = 0, WindowStyle = 0 };
            _src = new HwndSource(p);
            _src.AddHook(Hook);
            if (!NativeMethods.AddClipboardFormatListener(_src.Handle)) Logger.Info("Clipboard listener could not be registered");
        }
        catch (Exception ex) { Logger.Error("Clipboard module failed to start", ex); Detach(); }
    }

    private void Detach()
    {
        try
        {
            if (_src != null) { NativeMethods.RemoveClipboardFormatListener(_src.Handle); _src.RemoveHook(Hook); _src.Dispose(); }
        }
        catch { }
        _src = null; _latest = null;
        _debounce.Stop(); _expire.Stop();
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_CLIPBOARDUPDATE) { _debounce.Stop(); _debounce.Start(); }   // apps often update several times in a row
        return IntPtr.Zero;
    }

    private static bool FlagIsZero(string format)
    {
        try
        {
            if (!Clipboard.ContainsData(format)) return false;
            if (Clipboard.GetDataObject()?.GetData(format) is MemoryStream ms && ms.Length >= 4)
            {
                var b = new byte[4]; ms.Position = 0; ms.Read(b, 0, 4);
                return BitConverter.ToInt32(b, 0) == 0;
            }
        }
        catch { }
        return false;
    }

    private void Read()
    {
        if (DateTime.UtcNow < _ignoreUntil || !(_ctx.Settings.ClipboardPreview || _ctx.Settings.SmartClipboard || _ctx.Settings.LinkCheck)) return;   // our own "copy again" write
        try
        {
            if (Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing") || FlagIsZero("CanIncludeInClipboardHistory")) return;
            if (!Clipboard.ContainsText()) return;
            string text = Clipboard.GetText();
            _retries = 0;
            if (string.IsNullOrWhiteSpace(text) || ClipboardClassifier.LooksSensitive(text)) return;
            if (text.Length > 2000) text = text.Substring(0, 2000);
            _latest = text;
            _expire.Stop(); _expire.Start();
            _ctx.Bus.Publish(new ClipboardCopied(text));
        }
        catch (ExternalException)        // clipboard briefly locked by another app: retry a few times
        {
            if (_retries++ < 3) { _debounce.Stop(); _debounce.Start(); }
        }
        catch (Exception ex) { Logger.Error("Clipboard read failed", ex); }   // never log the content
    }

    /// <summary>The island's own short clipboard use (a layout fix, a copied code): no "copied" card for it.</summary>
    public void Suppress(TimeSpan d) => _ignoreUntil = DateTime.UtcNow + d;

    /// <summary>Put the previewed text back on the clipboard ("copy again").</summary>
    public void CopyAgain(string text)
    {
        try
        {
            _ignoreUntil = DateTime.UtcNow.AddMilliseconds(800);
            Clipboard.SetText(text);
        }
        catch (Exception ex) { Logger.Error("Copy again failed", ex); }
    }

    public void Dispose()
    {
        if (_ctx != null) _ctx.Settings.Changed -= Apply;
        Detach();
    }
}
