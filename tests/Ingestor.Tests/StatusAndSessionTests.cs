using Ingestor.PriceSources;
using Ingestor.Status;
using Shared.Contracts;

namespace Ingestor.Tests;

public class StatusAndSessionTests
{
    private static List<SystemStatusMessage> Drain(AssetStatusBoard board)
    {
        var list = new List<SystemStatusMessage>();
        while (board.Changes.TryRead(out var status)) list.Add(status);
        return list;
    }

    [Fact]
    public void Status_changes_are_queued_but_routine_quotes_are_not()
    {
        var board = new AssetStatusBoard(TimeProvider.System, "simulated");

        board.Starting("PETR4");
        board.QuotePublished("PETR4", DateTimeOffset.UtcNow);
        board.QuotePublished("PETR4", DateTimeOffset.UtcNow);  // ok -> ok: only in the periodic snapshot
        board.Failed("PETR4", "timeout");
        board.Failed("PETR4", "timeout");                      // same error: no change
        board.Failed("PETR4", "HTTP 500");                     // new error text: change
        board.Stopped("PETR4");

        Assert.Equal(
            [AssetStatuses.Starting, AssetStatuses.Ok, AssetStatuses.Failing, AssetStatuses.Failing, AssetStatuses.Stopped],
            Drain(board).Select(s => s.Status));
        Assert.Empty(board.Snapshot());
    }

    [Fact]
    public void Every_status_carries_the_polling_interval()
    {
        var board = new AssetStatusBoard(TimeProvider.System, "simulated", TimeSpan.FromSeconds(5));
        board.Starting("PETR4");
        board.Failed("PETR4", "timeout");

        Assert.All(Drain(board), s => Assert.Equal(5, s.IntervalSeconds));
        Assert.Equal(5, board.Snapshot().Single().IntervalSeconds);
    }

    [Fact]
    public void Long_errors_are_summarized()
    {
        var board = new AssetStatusBoard(TimeProvider.System, "brapi");
        board.Failed("PETR4", new string('x', 1000));
        Assert.Equal(200, board.Get("PETR4")!.LastError!.Length);
    }

    [Theory]
    [InlineData("2026-12-07T13:00:00Z", true)]   // Monday 10:00 in B3 (UTC-3)
    [InlineData("2026-12-07T12:59:00Z", false)]  // 09:59
    [InlineData("2026-12-07T19:59:00Z", true)]   // 16:59
    [InlineData("2026-12-07T20:00:00Z", false)]  // 17:00
    [InlineData("2026-12-05T15:00:00Z", false)]  // Saturday
    [InlineData("2026-12-06T15:00:00Z", false)]  // Sunday
    public void B3_session_is_weekdays_from_10_to_17_local_time(string utc, bool open)
    {
        Assert.Equal(open, B3Session.IsOpen(DateTimeOffset.Parse(utc), new TimeOnly(10, 0), new TimeOnly(17, 0)));
    }
}
