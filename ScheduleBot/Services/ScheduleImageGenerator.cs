using System.Drawing;
using System.Drawing.Imaging;
using ScheduleBot.Data;
using ScheduleBot.Models;
using Microsoft.EntityFrameworkCore;

namespace ScheduleBot.Services
{
    public class ScheduleImageGenerator
    {
        private readonly BotDbContext _context;

        public ScheduleImageGenerator()
        {
            _context = new BotDbContext();
        }

        public async Task<Stream> GenerateScheduleImage(DateTime weekStart)
        {
            var employees = await _context.Employees.Where(e => e.IsActive).ToListAsync();
            var preferences = await _context.ShiftPreferences
                .Where(p => p.WeekStart == weekStart)
                .Include(p => p.Employee)
                .ToListAsync();

            int cellWidth = 120;
            int cellHeight = 40;
            int headerHeight = 60;
            int leftMargin = 150;

            int width = leftMargin + (7 * cellWidth);
            int height = headerHeight + (employees.Count * cellHeight);

            using var bitmap = new Bitmap(width, height);
            using var graphics = Graphics.FromImage(bitmap);

            graphics.Clear(Color.White);

            var headerFont = new Font("Arial", 12, FontStyle.Bold);
            var cellFont = new Font("Arial", 8);
            var smallFont = new Font("Arial", 7);

            // Изменено на "следующую неделю"
            graphics.DrawString($"Расписание на следующую неделю: {weekStart:dd.MM.yyyy} - {weekStart.AddDays(6):dd.MM.yyyy}",
                              headerFont, Brushes.Black, 10, 10);

            string[] days = { "Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс" };
            for (int i = 0; i < 7; i++)
            {
                var dayDate = weekStart.AddDays(i);
                var dayText = $"{days[i]}\n{dayDate:dd.MM}";

                var rect = new Rectangle(leftMargin + (i * cellWidth), headerHeight - 30, cellWidth, 30);
                graphics.DrawRectangle(Pens.Black, rect);

                var stringFormat = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center
                };
                graphics.DrawString(dayText, smallFont, Brushes.Black, rect, stringFormat);
            }

            for (int empIndex = 0; empIndex < employees.Count; empIndex++)
            {
                var employee = employees[empIndex];
                var yPos = headerHeight + (empIndex * cellHeight);

                var nameRect = new Rectangle(0, yPos, leftMargin, cellHeight);
                graphics.DrawRectangle(Pens.Black, nameRect);

                var stringFormat = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center
                };
                graphics.DrawString(employee.FullName, cellFont, Brushes.Black, nameRect, stringFormat);

                for (int day = 0; day < 7; day++)
                {
                    var currentDay = (DayOfWeek)((day + 1) % 7);
                    var preference = preferences.FirstOrDefault(p =>
                        p.EmployeeId == employee.Id && p.Day == currentDay);

                    var cellRect = new Rectangle(leftMargin + (day * cellWidth), yPos, cellWidth, cellHeight);
                    graphics.DrawRectangle(Pens.Black, cellRect);

                    var (text, bgColor) = GetPreferenceDisplay(preference?.PreferenceText);
                    graphics.FillRectangle(new SolidBrush(bgColor), cellRect);

                    var textFormat = new StringFormat
                    {
                        Alignment = StringAlignment.Center,
                        LineAlignment = StringAlignment.Center
                    };
                    graphics.DrawString(text, smallFont, Brushes.Black, cellRect, textFormat);
                }
            }

            var stream = new MemoryStream();
            bitmap.Save(stream, ImageFormat.Png);
            stream.Position = 0;
            return stream;
        }

        private (string text, Color color) GetPreferenceDisplay(string preferenceText)
        {
            if (string.IsNullOrEmpty(preferenceText))
                return ("", Color.White);

            var lowerText = preferenceText.ToLower();

            if (lowerText == "любое время")
                return ("✅ Любое", Color.LightGreen);

            if (lowerText == "выходной")
                return ("❌ Выходной", Color.LightGray);

            var displayText = preferenceText.Length > 15 ?
                preferenceText.Substring(0, 12) + "..." : preferenceText;

            return ($"🕐 {displayText}", Color.LightYellow);
        }
    }
}