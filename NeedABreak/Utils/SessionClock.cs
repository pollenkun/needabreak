/*
 NEED A BREAK is an application intended to help you take care of your health while you work on a computer.
 It will encourage you to regularly have a break in order to rest your back and your eyes.
    Copyright (C) 2020  Benoit Rocco

    This program is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program.  If not, see <https://www.gnu.org/licenses/>.
*/
using System;

namespace NeedABreak.Utils
{
    internal sealed class SessionClock
    {
        private bool _locked;
        private bool _sleeping;
        private bool _wokeWhileLocked;
        private DateTime _lastChange;
        private TimeSpan _screenTime;

        public bool IsActive => !_locked && !_sleeping;
        public DateTime CountdownStart { get; set; }

        public SessionClock(DateTime now, TimeSpan screenTime)
        {
            CountdownStart = _lastChange = now;
            _screenTime = screenTime;
        }

        public double GetMinutesLeft(DateTime now, int delaySeconds)
        {
            return delaySeconds / 60d - (now - CountdownStart).TotalMinutes;
        }

        public void SetSleeping(bool sleeping, DateTime now)
        {
            SaveScreenTime(now);
            _sleeping = sleeping;
            if (!sleeping)
            {
                // Windows can resume without a session unlock.
                _wokeWhileLocked = _locked;
                CountdownStart = now;
            }
        }

        public void SetLocked(bool locked, DateTime now, bool isSuspended)
        {
            SaveScreenTime(now);
            _locked = locked;
            if (!locked && (!isSuspended || _wokeWhileLocked))
            {
                _wokeWhileLocked = false;
                CountdownStart = now;
            }
        }

        private void SaveScreenTime(DateTime now)
        {
            // Account for the previous state before changing either flag.
            _screenTime = GetTodayScreenTime(now);
            _lastChange = now;
        }

        public TimeSpan GetTodayScreenTime(DateTime now)
        {
            if (_lastChange.Date != now.Date)
            {
                return IsActive ? now.TimeOfDay : TimeSpan.Zero;
            }

            return IsActive ? _screenTime + (now - _lastChange) : _screenTime;
        }
    }
}
