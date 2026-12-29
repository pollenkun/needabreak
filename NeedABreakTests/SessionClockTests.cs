using NeedABreak.Utils;
using Xunit;

namespace NeedABreakTests
{
    public class SessionClockTests
    {
        private static readonly DateTime _start = new DateTime(2024, 4, 22, 9, 0, 0);

        [Fact]
        public void ResumeWithoutUnlockRestartsCountdownAfterOvernightSleep()
        {
            var clock = new SessionClock(_start, TimeSpan.FromHours(2));
            clock.SetSleeping(true, _start.AddMinutes(59));
            Assert.False(clock.IsActive);

            var wake = _start.AddDays(1);
            clock.SetSleeping(false, wake);

            Assert.True(clock.IsActive);
            Assert.Equal(60, clock.GetMinutesLeft(wake, 3600));
            Assert.Equal(59, clock.GetMinutesLeft(wake.AddMinutes(1), 3600));
            Assert.Equal(TimeSpan.FromMinutes(1), clock.GetTodayScreenTime(wake.AddMinutes(1)));
        }

        [Fact]
        public void SameDaySleepPreservesPreviousScreenTime()
        {
            var clock = new SessionClock(_start, TimeSpan.FromMinutes(15));
            clock.SetSleeping(true, _start.AddMinutes(10));
            Assert.Equal(TimeSpan.FromMinutes(25), clock.GetTodayScreenTime(_start.AddMinutes(30)));

            clock.SetSleeping(false, _start.AddHours(1));
            Assert.Equal(TimeSpan.FromMinutes(30), clock.GetTodayScreenTime(_start.AddMinutes(65)));
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public void OverlappingLockAndSleepCountOnlyActiveTime(bool lockFirst, bool wakeFirst)
        {
            var clock = new SessionClock(_start, TimeSpan.Zero);
            if (lockFirst)
            {
                clock.SetLocked(true, _start.AddMinutes(5), isSuspended: false);
                clock.SetSleeping(true, _start.AddMinutes(6));
            }
            else
            {
                clock.SetSleeping(true, _start.AddMinutes(5));
                clock.SetLocked(true, _start.AddMinutes(6), isSuspended: false);
            }

            var wake = _start.AddHours(1);
            if (wakeFirst)
            {
                clock.SetSleeping(false, wake);
                Assert.False(clock.IsActive);
                clock.SetLocked(false, wake.AddMinutes(1), isSuspended: false);
            }
            else
            {
                clock.SetLocked(false, wake, isSuspended: false);
                Assert.False(clock.IsActive);
                clock.SetSleeping(false, wake.AddMinutes(1));
            }

            Assert.True(clock.IsActive);
            Assert.Equal(30, clock.GetMinutesLeft(wake.AddMinutes(1), 1800));
            Assert.Equal(TimeSpan.FromMinutes(6), clock.GetTodayScreenTime(wake.AddMinutes(2)));
        }

        [Fact]
        public void WakeWhileLockedGivesAFullIntervalOnUnlockEvenInDoNotDisturb()
        {
            var clock = new SessionClock(_start, TimeSpan.Zero);
            clock.SetLocked(true, _start.AddMinutes(5), isSuspended: true);
            clock.SetSleeping(true, _start.AddMinutes(10));
            clock.SetSleeping(false, _start.AddHours(1));
            Assert.False(clock.IsActive);

            var unlock = _start.AddHours(3);
            clock.SetLocked(false, unlock, isSuspended: true);
            Assert.Equal(60, clock.GetMinutesLeft(unlock, 3600));
            Assert.Equal(TimeSpan.FromMinutes(5), clock.GetTodayScreenTime(unlock));
        }

        [Fact]
        public void UnlockWhileDoNotDisturbIsEnabledKeepsTheExistingCountdown()
        {
            var clock = new SessionClock(_start, TimeSpan.Zero);
            clock.SetLocked(true, _start.AddMinutes(5), isSuspended: true);
            clock.SetLocked(false, _start.AddMinutes(10), isSuspended: true);

            Assert.Equal(_start, clock.CountdownStart);
        }
    }
}
