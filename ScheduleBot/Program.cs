using ScheduleBot.Services;
using ScheduleBot.Data;

namespace ScheduleBot
{
    class Program
    {
        static async Task Main(string[] args)
        {
            var botToken = "8458111413:AAFb8AUJrVapGXolNXEj6aV1VbTzu4zJUDA";

            Console.WriteLine("🤖 Запуск бота управления расписанием Burger King...");
            Console.WriteLine("===================================================");

            // Инициализация базы
            using (var context = new BotDbContext())
            {
                context.Database.EnsureCreated();
                Console.WriteLine("✅ База данных готова");
            }

            var botService = new TelegramBotService(botToken);

            // Проверка токена
            if (!await botService.TestBotTokenAsync())
            {
                Console.WriteLine("Нажмите любую клавишу для выхода...");
                Console.ReadKey();
                return;
            }

            var scheduleManager = new ScheduleManagerService(botService);

            Console.WriteLine("===================================================");
            Console.WriteLine("🚀 Бот готов к работе!");
            Console.WriteLine("📅 Отправьте /start вашему боту в Telegram");
            Console.WriteLine("⏰ Сбор пожеланий закрывается каждое воскресенье в 13:00");
            Console.WriteLine("===================================================");

            await botService.StartBotAsync();
        }
    }
}