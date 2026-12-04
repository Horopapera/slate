// Slate: a calendar on the clock (feature 11). STUB from the foundation: the media-and-calendar unit replaces this
// whole file. Until then a click on the clock opens Windows' own calendar and notifications (Ext.ClockClick).
using System;
using System.Windows;

namespace Slate
{
    public static class CalendarFlyout
    {
        // 42 dates, starting on the first firstDay on or before the 1st of the month.
        public static DateTime[] MonthGrid(int year, int month, DayOfWeek firstDay) { return new DateTime[0]; }
        public static void Toggle(FrameworkElement anchor) { Keys.NotificationsAndCalendar(); }
        public static void Init() { }
        public static void Shutdown() { }
        public static void SelfTest(Action<bool, string> check, string root) { }
    }
}
