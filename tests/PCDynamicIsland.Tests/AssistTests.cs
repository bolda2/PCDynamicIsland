using System;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

public class AssistTests
{
    private static MoveStep Step(MoveKind kind, string who) => new(kind, 50, 50, 60, 50, who);

    private static GoalMove Move(string assist, params MoveStep[] steps) => new(steps, 50, NetHeight.Low, 3, "Hugo Larsson", assist, false, false);

    [Fact]
    public void TheAssistersLastPassIsTheOneMarked()
    {
        var m = Move("Rodrigo Muniz", Step(MoveKind.Pass, "Rodrigo Muniz"), Step(MoveKind.Pass, "César Palacios"), Step(MoveKind.Pass, "Muniz"),
            Step(MoveKind.Carry, "Hugo Larsson"), Step(MoveKind.Goal, "Hugo Larsson"));
        Assert.Equal(2, GoalMoves.AssistStep(m));
    }

    [Fact]
    public void NothingIsGuessedWhenTheNamesDoNotMeet()
    {
        Assert.Equal(-1, GoalMoves.AssistStep(Move("", Step(MoveKind.Pass, "A B"), Step(MoveKind.Goal, "Hugo Larsson"))));
        Assert.Equal(-1, GoalMoves.AssistStep(Move("Someone Else", Step(MoveKind.Pass, "A B"), Step(MoveKind.Goal, "Hugo Larsson"))));
        Assert.Equal(-1, GoalMoves.AssistStep(Move("A B", Step(MoveKind.Carry, "A B"), Step(MoveKind.Goal, "Hugo Larsson"))));   // a run is not an assist
    }

    [Fact]
    public void TheGoalCardCarriesWhoSetItUp()
    {
        var match = new FootballMatch("m", "eng.1", "Everton", "EVE", 0xFF1F4DB8, 0, "Fulham", "FUL", 0xFFF5F5F5, 1, "in", "STATUS_IN_PROGRESS", "22'", "",
            DateTime.UtcNow, Array.Empty<GoalInfo>(), Array.Empty<CardInfo>(), "368", "370");
        var card = MoreCards.Goal(match, new GoalInfo("Hugo Larsson", "22'", false, false, false));
        Assert.Equal("", card.Match!.Assist);
        Assert.Equal("Rodrigo Muniz", MoreCards.WithMove(card, Move("Rodrigo Muniz", Step(MoveKind.Goal, "Hugo Larsson"))).Match!.Assist);
        Assert.Equal("Rodrigo Muniz", MoreCards.WithAssist(card, "Rodrigo Muniz").Match!.Assist);
    }
}
