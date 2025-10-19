using ScheduleBot.Data;
using ScheduleBot.Models;
using System.Timers;
using Microsoft.EntityFrameworkCore;

namespace ScheduleBot.Services
{
    public class ScheduleManagerService
    {
        private readonly TelegramBotService _botService;
        private readonly ScheduleImageGenerator _imageGenerator;
        private readonly System.Timers.Timer _timer;

        public ScheduleManagerService(TelegramBotService botService)
        {
            _botService = botService;
            _imageGenerator = new ScheduleImageGenerator();
            _timer = new System.Timers.Timer(60000);
            _timer.Elapsed += CheckScheduleDeadline;
            _timer.Start();

            Console.WriteLine("✅ Менеджер расписания запущен");
        }

        private async void CheckScheduleDeadline(object sender, ElapsedEventArgs e)
        {
            var now = DateTime.Now;

            if (now.DayOfWeek == DayOfWeek.Sunday && now.Hour == 13 && now.Minute == 0)
            {
                Console.WriteLine("⏰ Воскресенье 13:00 - закрываем сбор пожеланий");
                await CloseCurrentWeekAndStartNew();
            }
        }

        public async Task CloseCurrentWeekAndStartNew()
        {
            var currentWeekStart = GetCurrentWeekStart();

            await GenerateAndSendScheduleToAdmin(currentWeekStart);
            await NotifyEmployeesAboutDeadline();

            Console.WriteLine($"✅ Неделя {currentWeekStart:dd.MM.yyyy} закрыта");
        }

        private async Task GenerateAndSendScheduleToAdmin(DateTime weekStart)
        {
            try
            {
                using var imageStream = await _imageGenerator.GenerateScheduleImage(weekStart);
                await _botService.SendScheduleToAdminAsync(imageStream, weekStart, CancellationToken.None);
                Console.WriteLine($"✅ Расписание отправлено админу");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Ошибка отправки расписания: {ex.Message}");
            }
        }

        private async Task NotifyEmployeesAboutDeadline()
        {
            using var context = new BotDbContext();
            var employees = await context.Employees.Where(e => e.IsActive).ToListAsync();

            foreach (var employee in employees)
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    await _botService.SendTextMessageToEmployeeAsync(
                        employee.TelegramId,
                        "📢 <b>Сбор пожеланий закрыт!</b>\n\n" +
                        "Пожелания на следующую неделю больше не принимаются.\n" + // Изменено на "следующую неделю"
                        "Новый сбор откроется в понедельник.",
                        cts.Token);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"⚠️ Не удалось уведомить {employee.FullName}: {ex.Message}");
                }
            }
        }

        private DateTime GetCurrentWeekStart()
        {
            var today = DateTime.Today;
            var diff = (7 + (today.DayOfWeek - DayOfWeek.Monday)) % 7;
            var currentWeekStart = today.AddDays(-diff).Date;

            // Возвращаем начало следующей недели
            return currentWeekStart.AddDays(7);
        }
    }
}