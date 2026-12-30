using Fluxy.Application.PlayerApi.Utils;
using Fluxy.Core.PlayerApi.Rows;

namespace Fluxy.UnitTests.PlayerApi
{
    /// <summary>
    /// Short-EPG window boundaries: latest previous, current, two earliest future, ordered and
    /// deduplicated.
    /// </summary>
    public sealed class PlayerApiShortEpgWindowTests
    {
        private static readonly DateTimeOffset Now =
            new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        [Fact]
        public void SelectsPreviousCurrentAndTwoFutureInStartOrder()
        {
            var early = Row(Now.AddHours(-4), Now.AddHours(-3), "early");
            var previous = Row(Now.AddHours(-1), Now.AddMinutes(-1), "previous");
            var older = Row(Now.AddHours(-3), Now.AddHours(-2), "older");
            var current = Row(Now.AddMinutes(-30), Now.AddMinutes(30), "current");
            var next1 = Row(Now.AddMinutes(31), Now.AddMinutes(60), "next1");
            var next2 = Row(Now.AddMinutes(61), Now.AddMinutes(90), "next2");
            var next3 = Row(Now.AddMinutes(91), Now.AddMinutes(120), "next3");

            var selected = PlayerApiShortEpgWindow.Select(
                [next3, next1, current, older, early, next2, previous],
                Now);

            Assert.Equal(
                [previous.Id, current.Id, next1.Id, next2.Id],
                selected.Select(item => item.Id).ToArray());
        }

        [Fact]
        public void BoundaryInstantsDecideTheSlot()
        {
            // end_date == now counts as previous; start_date == now counts as current.
            var previous = Row(Now.AddHours(-1), Now, "previous");
            var current = Row(Now, Now.AddHours(1), "current");

            var selected = PlayerApiShortEpgWindow.Select([current, previous], Now);

            Assert.Equal([previous.Id, current.Id], selected.Select(item => item.Id).ToArray());
        }

        [Fact]
        public void MissingSlotsAreSimplyOmitted()
        {
            var next = Row(Now.AddMinutes(5), Now.AddMinutes(10), "next");

            var selected = PlayerApiShortEpgWindow.Select([next], Now);

            Assert.Equal([next.Id], selected.Select(item => item.Id).ToArray());
        }

        [Fact]
        public void EmptyInputReturnsEmpty()
        {
            Assert.Empty(PlayerApiShortEpgWindow.Select([], Now));
        }

        [Fact]
        public void RowsAreNeverDuplicated()
        {
            var previous = Row(Now.AddHours(-1), Now, "previous");
            var current = Row(Now.AddMinutes(-1), Now.AddHours(1), "current");

            var selected = PlayerApiShortEpgWindow.Select([previous, current, previous, current], Now);

            Assert.Equal(2, selected.Count);
            Assert.Equal(2, selected.Select(row => row.Id).Distinct().Count());
        }

        private static PlayerApiProgrammeRow Row(
            DateTimeOffset start,
            DateTimeOffset end,
            string title) => new()
        {
            Id = Guid.NewGuid(),
            ChannelId = "channel",
            Title = title,
            Language = null,
            StartDate = start,
            EndDate = end,
            Description = null
        };
    }
}
