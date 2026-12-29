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
using log4net;
using Microsoft.Win32;
using NeedABreak.Properties;
using NeedABreak.Utils;
using System;
using System.Configuration;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Timers;
using System.Windows;
using System.Windows.Threading;

[assembly:InternalsVisibleTo("NeedABreakTests")]
namespace NeedABreak
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private static readonly SessionClock _clock;
#if !DEBUG
        private static System.Threading.Mutex mutex; 
#endif
        public static int Delay { get; set; } = Settings.Delay;
        private static readonly DispatcherTimer _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(Delay > 120 ? 60 : 10)
        };
#if DEBUG
        private static Timer _debugTimer = new Timer(1000);
#endif

        /// <summary>
        /// Vrai quand l'application est en mode "ne pas déranger"
        /// </summary>
        public static bool IsSuspended { get; set; }

        public static SuspensionCause SuspensionCause { get; set; }

        // hack: Timer to workaround an issue on Windows 11 (PreviewOpenTooltip event not raised) : https://github.com/hardcodet/wpf-notifyicon/issues/65
        private static Timer _updateToolTipTimer;

        public static ILog Logger { get; private set; }

        private static Settings Settings => Settings.Default;

        static App()
        {
            // Uncomment to force a different language for UI testing
            //System.Threading.Thread.CurrentThread.CurrentUICulture = new System.Globalization.CultureInfo("en");
            //System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("en");
            ConfigureLog4Net();

#if DEBUG
            Logger.Debug($"User settings path = {ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.PerUserRoamingAndLocal).FilePath}");
#endif
            var now = DateTime.Now;
            TimeSpan interruptionDuration = now - Settings.ExitTime;
            TimeSpan screenTime = TimeSpan.Zero;

            if (Settings.DayStart == now.Date)
            {
                screenTime = Settings.TodayScreenTime;

                if (interruptionDuration.TotalMinutes < 5)
                {
                    // If the interruption was less than 5 minutes it is considered screen time (no break)
                    screenTime += interruptionDuration;
                }
            }

            _clock = new SessionClock(now, screenTime);
            if (interruptionDuration.TotalMinutes < 5)
            {
                // Restore countdown when interruption was less than five minutes
                _clock.CountdownStart = Settings.StartCountDown;
            }
        }

        private static void ConfigureLog4Net()
        {
            // default log path (can be changed in .config)
            log4net.GlobalContext.Properties["LogFilePath"] = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "NeedABreak Logs", "needabreak.log");
            log4net.Config.XmlConfigurator.Configure();
            Logger = LogManager.GetLogger(typeof(App));
        }

        public App()
        {
#if !DEBUG
            mutex = new System.Threading.Mutex(false, "Local\\NeedABreakInstance");
            if (!mutex.WaitOne(0, false))
            {
                Logger.Info("Application already running");
                Current.Shutdown();
                return;
            } 
#endif
            InitializeComponent();

            _timer.Tick += Timer_Tick;
#if DEBUG
            _debugTimer.Elapsed += _debugTimer_Elapsed;
            _debugTimer.Start();
#endif
            _updateToolTipTimer = new Timer();
            _updateToolTipTimer.Interval = 1000;
            _updateToolTipTimer.Elapsed += UpdateToolTipTimer_Elapsed;
            _updateToolTipTimer.Start();

            StartTimer();
            SystemEvents.SessionSwitch += SystemEvents_SessionSwitch;
            SystemEvents.PowerModeChanged += SystemEvents_PowerModeChanged;

            Exit += App_Exit;

            Logger.Debug("App ctor end");
        }

        private void App_Exit(object sender, ExitEventArgs e)
        {
            SystemEvents.SessionSwitch -= SystemEvents_SessionSwitch;
            SystemEvents.PowerModeChanged -= SystemEvents_PowerModeChanged;
            StopTimer();
            _updateToolTipTimer.Stop();

            // Store today screen time to restore it when app is launched
            var now = DateTime.Now;
            Settings.TodayScreenTime = _clock.GetTodayScreenTime(now);
            Settings.DayStart = now.Date;
            Settings.ExitTime = now;
            Settings.StartCountDown = _clock.CountdownStart;
            Settings.Save();
        }

        private async void UpdateToolTipTimer_Elapsed(object sender, ElapsedEventArgs e)
        {
            await Current.Dispatcher.InvokeAsync(() =>
            {
                var mainWindow = GetMainWindow();
                mainWindow.UpdateToolTip();
            });
        }

#if DEBUG
        private void _debugTimer_Elapsed(object sender, ElapsedEventArgs e)
        {
            System.Diagnostics.Debug.WriteLine("inactive time = " + UserActivity.GetInactiveTime());
        }
#endif

        private async void Timer_Tick(object sender, EventArgs e)
        {
            if (IsSuspended && SuspensionCause == SuspensionCause.Manual)
            {
                // App was manually suspended, only user can unsuspend it
                return;
            }

            if (Settings.AutomaticSuspension)
            {
                UserNotificationState state = QueryUserNotificationState.GetState();

                if (IsSuspended)
                {
                    // App was automatically suspended, shall we unsuspend it ?
                    if (state == UserNotificationState.AcceptsNotifications)
                    {
                        Resume();
                    }
                    else
                    {
                        return;
                    }
                }
                else
                {
                    // App is not suspended, shall we automatically suspend it ?
                    switch (state)
                    {
                        case UserNotificationState.Busy:
                        case UserNotificationState.RunningDirect3dFullScreen:
                        case UserNotificationState.PresentationMode:
                            Suspend(SuspensionCause.Automatic);
                            return;
                    }
                }
            }

            double minutesLeft = GetMinutesLeft();

            if (minutesLeft <= 0)
            {
                await TimesUp();
            }
            else if (minutesLeft <= 1)
            {
                GetMainWindow().ShowCustomBalloon();
            }
        }

        internal static async Task TimesUp()
        {
            // stop timer to avoid reintrance in case user stay active for more than 60 seconds
            StopTimer();

            var window = GetMainWindow();
            var token = window.LockCancellationToken;
            var start = _clock.CountdownStart;
            try
            {
                await new UserActivity().WaitForUserToBeIdleAsync(token);
                token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Sleep or lock interrupted the wait. The next session owns its timer.
                return;
            }

            if (!IsSuspended && _clock.CountdownStart == start)
            {
                await window.StartLockWorkStationAsync();
            }

            if (_clock.IsActive)
            {
                StartTimer();
            }
        }

        private static void StartTimer()
        {
            _timer.Start();
        }

        private static void StopTimer()
        {
            _timer.Stop();
        }

        public static double GetMinutesLeft()
        {
            return _clock.GetMinutesLeft(DateTime.Now, Delay);
        }

        private static MainWindow GetMainWindow()
        {
            return Current.MainWindow as MainWindow;
        }

        private void SystemEvents_PowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode is PowerModes.Suspend or PowerModes.Resume)
            {
                Dispatcher.Invoke(() =>
                {
                    _clock.SetSleeping(e.Mode == PowerModes.Suspend, DateTime.Now);
                    UpdateSessionTimers();
                });
            }
        }

        private void SystemEvents_SessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)
            {
                Dispatcher.Invoke(() =>
                {
                    Logger.Debug(e.Reason);
                    bool locked = e.Reason == SessionSwitchReason.SessionLock;
                    _clock.SetLocked(locked, DateTime.Now, IsSuspended);
                    UpdateSessionTimers();
                    if (!locked)
                    {
                        GetMainWindow()?.OnSessionUnlock();
                    }
                });
            }
        }

        private static void UpdateSessionTimers()
        {
            GetMainWindow()?.DismissBreakReminder();
            if (_clock.IsActive)
            {
                StartTimer();
                _updateToolTipTimer.Start();
            }
            else
            {
                StopTimer();
                _updateToolTipTimer.Stop();
            }
        }

        internal static void ResetCountdown()
        {
            _clock.CountdownStart = DateTime.Now;
        }

        internal static void ShiftCountdown()
        {
            _clock.CountdownStart += TimeSpan.FromMinutes(Delay / 1080d);       // time skew proportional to Delay. For a 90 minutes delay it gives 5 minutes time skew which delay lock time to 5 minutes (Delay modification is forbidden)
        }

        internal static void Suspend(SuspensionCause suspensionCause = SuspensionCause.Manual)
        {
            IsSuspended = true;
            SuspensionCause = suspensionCause;
            NotifySuspensionStateChanged();
        }

        internal static void Resume()
        {
            IsSuspended = false;
            SuspensionCause = SuspensionCause.Undefined;
            NotifySuspensionStateChanged();
        }

        private static void NotifySuspensionStateChanged()
        {
            Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                var mainWindow = GetMainWindow();
                mainWindow.NotifySuspensionStateChanged();
            }));
        }

        public static TimeSpan GetTodayScreenTime()
        {
            return _clock.GetTodayScreenTime(DateTime.Now);
        }
    }
}
