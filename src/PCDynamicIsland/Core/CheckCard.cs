using System.Collections.Generic;

namespace PCDynamicIsland.Core;

/// <summary>One line of a check-up card, made to be read at a glance: an icon in its colour, a few words, one short line under them, a big
/// value on the side, an optional bar (0..1, -1 none) and a button that opens the fix.</summary>
public sealed record CheckRow(string Icon, uint Argb, string Title, string Detail = "", string Value = "", string Button = "", string Open = "", double Bar = -1);

/// <summary>A card of such rows: a headline with how many things need you in a ring (<paramref name="Count"/> -1 = the icon instead), the
/// rows, and what is fine in a quiet line at the bottom.</summary>
public sealed record CheckCard(string Title, string Subtitle, int Count, uint Accent, IReadOnlyList<CheckRow> Rows, IReadOnlyList<string> Fine, string Icon = "");
