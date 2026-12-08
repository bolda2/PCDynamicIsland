using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>Remembers each day's temperatures (a small file in the island's own folder, half a year at most), so the weekly doctor can
/// tell when the dust starts to show. A reading a minute while Argus Monitor has them.</summary>
public sealed class ThermalLogModule : IIslandModule
{
    public string Name => "Temperature history";
    private readonly ThermalModule _thermal;
    private readonly Func<double?> _outdoor;
    private readonly object _gate = new();
    private List<ThermalDay> _days = new();
    private Timer? _timer;
    private int _unsaved;

    public ThermalLogModule(ThermalModule thermal, Func<double?> outdoor) { _thermal = thermal; _outdoor = outdoor; }

    private static string FilePath => Path.Combine(Logger.Dir, "temps.json");

    public IReadOnlyList<ThermalDay> Days { get { lock (_gate) return _days.ToList(); } }

    public void Start(IslandContext ctx)
    {
        try { if (File.Exists(FilePath)) _days = JsonSerializer.Deserialize<List<ThermalDay>>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception ex) { Logger.Info("Temperature history unreadable: " + ex.GetType().Name); }
        _timer = new Timer(_ => Sample(), null, TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(60));
    }

    private void Sample()
    {
        try
        {
            var t = _thermal.Latest;
            if (t == null || (t.CpuTemp == null && t.GpuTemp == null)) return;
            string day = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            lock (_gate)
            {
                var d = _days.FirstOrDefault(x => x.Day == day);
                if (d == null)
                {
                    _days.Add(d = new ThermalDay { Day = day });
                    if (_days.Count > 183) _days = _days.OrderBy(x => x.Day, StringComparer.Ordinal).TakeLast(183).ToList();
                }
                d.Add(t.CpuTemp, t.CpuLoad, t.GpuTemp, t.GpuLoad, _outdoor());
                if (++_unsaved >= 10) Save();
            }
        }
        catch (Exception ex) { Logger.Info("Temperature history: " + ex.GetType().Name); }
    }

    private void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(_days)); _unsaved = 0; }
        catch (Exception ex) { Logger.Info("Temperature history not saved: " + ex.GetType().Name); }
    }

    public void Dispose() { _timer?.Dispose(); lock (_gate) if (_unsaved > 0) Save(); }
}
