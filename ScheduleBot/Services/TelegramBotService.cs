using Telegram.Bot;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using ScheduleBot.Data;
using ScheduleBot.Models;
using Microsoft.EntityFrameworkCore;

namespace ScheduleBot.Services
{
    public class TelegramBotService
    {
        private readonly ITelegramBotClient _botClient;
        private readonly BotDbContext _context;
        private readonly string _adminUsername = "@adlik2033";
        private readonly Dictionary<long, (DayOfWeek day, DateTime weekStart)> _waitingForText = new();

        public TelegramBotService(string token)
        {
            _botClient = new TelegramBotClient(token);
            _context = new BotDbContext();
            _context.Database.EnsureCreated();
        }

        public async Task StartBotAsync()
        {
            try
            {
                Console.WriteLine("🔄 Запуск бота...");

                var me = await _botClient.GetMeAsync();
                Console.WriteLine($"✅ Бот @{me.Username} запущен!");

                var receiverOptions = new ReceiverOptions
                {
                    AllowedUpdates = Array.Empty<UpdateType>()
                };

                _botClient.StartReceiving(
                    updateHandler: HandleUpdateAsync,
                    pollingErrorHandler: HandlePollingErrorAsync,
                    receiverOptions: receiverOptions
                );

                Console.WriteLine("📢 Бот слушает сообщения...");
                await Task.Delay(-1);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"💥 Ошибка запуска: {ex.Message}");
            }
        }

        private async Task HandleUpdateAsync(ITelegramBotClient bot, Update update, CancellationToken cancellationToken)
        {
            try
            {
                if (update.Message is { } message)
                {
                    await HandleMessageAsync(message, cancellationToken);
                }
                else if (update.CallbackQuery is { } callbackQuery)
                {
                    await HandleCallbackQueryAsync(callbackQuery, cancellationToken);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка обработки: {ex.Message}");
            }
        }

        private Task HandlePollingErrorAsync(ITelegramBotClient bot, Exception exception, CancellationToken cancellationToken)
        {
            Console.WriteLine($"Ошибка polling: {exception.Message}");
            return Task.CompletedTask;
        }

        private async Task HandleMessageAsync(Message message, CancellationToken cancellationToken)
        {
            var chatId = message.Chat.Id;
            var text = message.Text ?? "";

            // Проверяем, ожидаем ли мы текст для пожелания
            if (_waitingForText.ContainsKey(chatId))
            {
                await SaveTextPreferenceAsync(chatId, text, cancellationToken);
                return;
            }

            // Обрабатываем команды только если не в состоянии ожидания текста
            switch (text)
            {
                case "/start":
                    await ShowMainMenuAsync(chatId, message.From, cancellationToken);
                    break;
                case "📋 Регистрация":
                    await StartRegistrationAsync(chatId, message.From?.Username, $"{message.From?.FirstName} {message.From?.LastName}".Trim(), cancellationToken);
                    break;
                case "📅 Указать пожелания":
                    await ShowScheduleMenuAsync(chatId, cancellationToken);
                    break;
                case "👀 Мои пожелания":
                    await ShowCurrentPreferencesAsync(chatId, cancellationToken);
                    break;
                case "📊 Таблица расписания":
                    await GenerateAndSendScheduleAsync(chatId, cancellationToken);
                    break;
                case "👑 Админ панель":
                    await HandleAdminCommandAsync(chatId, message.From, cancellationToken);
                    break;
            }
        }

        private async Task HandleCallbackQueryAsync(CallbackQuery callbackQuery, CancellationToken cancellationToken)
        {
            var chatId = callbackQuery.Message.Chat.Id;
            var data = callbackQuery.Data;

            if (data.StartsWith("preference_"))
            {
                var dayNumber = int.Parse(data.Split('_')[1]);
                var day = (DayOfWeek)(dayNumber % 7);
                await ShowPreferenceOptionsAsync(chatId, day, cancellationToken);
            }
            else if (data.StartsWith("quick_"))
            {
                var parts = data.Split('_');
                var day = (DayOfWeek)int.Parse(parts[1]);
                var preference = parts[2] switch
                {
                    "any" => "любое время",
                    "dayoff" => "выходной",
                    _ => ""
                };
                await SavePreferenceAsync(chatId, day, preference, cancellationToken);
            }
            else if (data == "text_input")
            {
                var (day, weekStart) = _waitingForText[chatId];

                // Удаляем предыдущее сообщение с кнопками
                try
                {
                    await _botClient.DeleteMessageAsync(chatId, callbackQuery.Message.MessageId, cancellationToken);
                }
                catch { }

                await _botClient.SendTextMessageAsync(
                    chatId: chatId,
                    text: $"✍️ <b>Введите пожелание для {GetDayName(day)}:</b>\n\n" +
                         "• <b>Примеры времени</b>: 8:00-17:00, 12:00-20:00, 10:00-18:00\n" +
                         "• <b>Или комментарий</b>: можно работать после 14:00\n\n" +
                         "<i>Ресторан работает с 08:00 до 24:00</i>\n\n" +
                         "❌ <b>Не используйте команды из меню</b>",
                    parseMode: ParseMode.Html,
                    cancellationToken: cancellationToken);
            }
            else if (data == "finish_preferences")
            {
                await FinishPreferencesAsync(chatId, cancellationToken);
            }
            else if (data == "back_to_days")
            {
                await ShowScheduleMenuAsync(chatId, cancellationToken);
            }

            try
            {
                await _botClient.DeleteMessageAsync(chatId, callbackQuery.Message.MessageId, cancellationToken);
            }
            catch { }
        }

        private async Task ShowPreferenceOptionsAsync(long chatId, DayOfWeek day, CancellationToken cancellationToken)
        {
            var employee = await _context.Employees.FirstOrDefaultAsync(e => e.TelegramId == chatId, cancellationToken);
            if (employee == null)
            {
                await _botClient.SendTextMessageAsync(chatId, "Сначала зарегистрируйтесь!", cancellationToken: cancellationToken);
                return;
            }

            var weekStart = GetCurrentWeekStart();
            _waitingForText[chatId] = (day, weekStart);

            var inlineKeyboard = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("⌨️ Написать время", "text_input") },
                new[]
                {
                    InlineKeyboardButton.WithCallbackData("✅ Любое время", $"quick_{(int)day}_any"),
                    InlineKeyboardButton.WithCallbackData("❌ Выходной", $"quick_{(int)day}_dayoff")
                },
                new[] { InlineKeyboardButton.WithCallbackData("↩️ Назад", "back_to_days") }
            });

            await _botClient.SendTextMessageAsync(
                chatId: chatId,
                text: $"🗓️ Выберите вариант для <b>{GetDayName(day)}</b>:\n\n" +
                     "• <b>Написать время</b> - укажите конкретное время\n" +
                     "• <b>Любое время</b> - готов работать в любое время\n" +
                     "• <b>Выходной</b> - не могу работать в этот день\n\n" +
                     "<i>Ресторан работает с 08:00 до 24:00</i>",
                parseMode: ParseMode.Html,
                replyMarkup: inlineKeyboard,
                cancellationToken: cancellationToken);
        }

        private async Task SaveTextPreferenceAsync(long chatId, string text, CancellationToken cancellationToken)
        {
            if (!_waitingForText.ContainsKey(chatId))
            {
                await _botClient.SendTextMessageAsync(chatId, "Ошибка. Начните заново.", cancellationToken: cancellationToken);
                return;
            }

            var (day, weekStart) = _waitingForText[chatId];
            _waitingForText.Remove(chatId);

            // Проверяем, не является ли текст одной из команд
            if (IsCommand(text))
            {
                await _botClient.SendTextMessageAsync(
                    chatId: chatId,
                    text: "❌ Нельзя использовать команды в качестве пожелания. Пожалуйста, введите время или комментарий.",
                    cancellationToken: cancellationToken);
                return;
            }

            if (text.Length > 100)
            {
                await _botClient.SendTextMessageAsync(chatId, "❌ Слишком длинный текст. Максимум 100 символов.", cancellationToken: cancellationToken);
                return;
            }

            await SavePreferenceAsync(chatId, day, text, cancellationToken);
        }

        // Метод для проверки, является ли текст командой
        private bool IsCommand(string text)
        {
            var commands = new[] {
                "/start", "📋 Регистрация", "📅 Указать пожелания",
                "👀 Мои пожелания", "📊 Таблица расписания", "👑 Админ панель"
            };
            return commands.Contains(text);
        }

        private async Task SavePreferenceAsync(long chatId, DayOfWeek day, string preferenceText, CancellationToken cancellationToken)
        {
            var employee = await _context.Employees.FirstOrDefaultAsync(e => e.TelegramId == chatId, cancellationToken);
            if (employee == null) return;

            var weekStart = GetCurrentWeekStart();
            var existingPreference = await _context.ShiftPreferences
                .FirstOrDefaultAsync(p => p.EmployeeId == employee.Id && p.WeekStart == weekStart && p.Day == day, cancellationToken);

            if (existingPreference != null)
            {
                existingPreference.PreferenceText = preferenceText;
                existingPreference.SubmittedAt = DateTime.Now;
            }
            else
            {
                var newPreference = new ShiftPreference
                {
                    EmployeeId = employee.Id,
                    WeekStart = weekStart,
                    Day = day,
                    PreferenceText = preferenceText,
                    SubmittedAt = DateTime.Now
                };
                _context.ShiftPreferences.Add(newPreference);
            }

            await _context.SaveChangesAsync(cancellationToken);

            var emoji = preferenceText.ToLower() switch
            {
                "любое время" => "✅",
                "выходной" => "❌",
                _ => "✍️"
            };

            // Более четкое сообщение о сохранении
            await _botClient.SendTextMessageAsync(
                chatId: chatId,
                text: $"{emoji} <b>Пожелание для {GetDayName(day)} сохранено:</b>\n{preferenceText}",
                parseMode: ParseMode.Html,
                cancellationToken: cancellationToken);

            // Предлагаем дальнейшие действия
            var inlineKeyboard = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("📅 Выбрать другой день", "back_to_days") },
                new[] { InlineKeyboardButton.WithCallbackData("✅ Завершить ввод пожеланий", "finish_preferences") }
            });

            await _botClient.SendTextMessageAsync(
                chatId: chatId,
                text: "Что вы хотите сделать дальше?",
                replyMarkup: inlineKeyboard,
                cancellationToken: cancellationToken);
        }

        private async Task ShowScheduleMenuAsync(long chatId, CancellationToken cancellationToken)
        {
            var employee = await _context.Employees.FirstOrDefaultAsync(e => e.TelegramId == chatId, cancellationToken);
            if (employee == null)
            {
                await _botClient.SendTextMessageAsync(chatId, "Сначала зарегистрируйтесь!", cancellationToken: cancellationToken);
                return;
            }

            var weekStart = GetCurrentWeekStart();
            var preferences = await _context.ShiftPreferences
                .Where(p => p.EmployeeId == employee.Id && p.WeekStart == weekStart)
                .ToListAsync(cancellationToken);

            var inlineKeyboard = new InlineKeyboardMarkup(new[]
            {
                new[]
                {
                    InlineKeyboardButton.WithCallbackData(GetDayButtonText(preferences, DayOfWeek.Monday), "preference_1"),
                    InlineKeyboardButton.WithCallbackData(GetDayButtonText(preferences, DayOfWeek.Tuesday), "preference_2")
                },
                new[]
                {
                    InlineKeyboardButton.WithCallbackData(GetDayButtonText(preferences, DayOfWeek.Wednesday), "preference_3"),
                    InlineKeyboardButton.WithCallbackData(GetDayButtonText(preferences, DayOfWeek.Thursday), "preference_4")
                },
                new[]
                {
                    InlineKeyboardButton.WithCallbackData(GetDayButtonText(preferences, DayOfWeek.Friday), "preference_5"),
                    InlineKeyboardButton.WithCallbackData(GetDayButtonText(preferences, DayOfWeek.Saturday), "preference_6")
                },
                new[]
                {
                    InlineKeyboardButton.WithCallbackData(GetDayButtonText(preferences, DayOfWeek.Sunday), "preference_7")
                },
                new[]
                {
                    InlineKeyboardButton.WithCallbackData("✅ Завершить", "finish_preferences")
                }
            });

            var preferencesText = GetPreferencesText(preferences);
            var weekEnd = weekStart.AddDays(6);

            await _botClient.SendTextMessageAsync(
                chatId: chatId,
                text: $"📅 <b>Пожелания на следующую неделю</b>\n" +
                     $"{weekStart:dd.MM.yyyy} - {weekEnd:dd.MM.yyyy}\n\n" +
                     $"{preferencesText}\n" +
                     "Выберите день:",
                parseMode: ParseMode.Html,
                replyMarkup: inlineKeyboard,
                cancellationToken: cancellationToken);
        }

        private string GetDayButtonText(List<ShiftPreference> preferences, DayOfWeek day)
        {
            var preference = preferences.FirstOrDefault(p => p.Day == day);
            var dayName = GetShortDayName(day);

            if (preference == null)
                return $"{dayName} ❓";

            var emoji = preference.PreferenceText.ToLower() switch
            {
                "любое время" => "✅",
                "выходной" => "❌",
                _ => "✍️"
            };

            return $"{dayName} {emoji}";
        }

        private async Task FinishPreferencesAsync(long chatId, CancellationToken cancellationToken)
        {
            await _botClient.SendTextMessageAsync(
                chatId: chatId,
                text: "🎉 <b>Пожелания сохранены!</b>\n\n" +
                     "Сбор закрывается в воскресенье в 13:00",
                parseMode: ParseMode.Html,
                cancellationToken: cancellationToken);

            await ShowMainMenuAsync(chatId, null, cancellationToken);
        }

        private async Task ShowCurrentPreferencesAsync(long chatId, CancellationToken cancellationToken)
        {
            var employee = await _context.Employees.FirstOrDefaultAsync(e => e.TelegramId == chatId, cancellationToken);
            if (employee == null)
            {
                await _botClient.SendTextMessageAsync(chatId, "Сначала зарегистрируйтесь!", cancellationToken: cancellationToken);
                return;
            }

            var weekStart = GetCurrentWeekStart();
            var preferences = await _context.ShiftPreferences
                .Where(p => p.EmployeeId == employee.Id && p.WeekStart == weekStart)
                .ToListAsync(cancellationToken);

            var preferencesText = GetPreferencesText(preferences);
            var weekEnd = weekStart.AddDays(6);

            await _botClient.SendTextMessageAsync(
                chatId: chatId,
                text: $"📋 <b>Ваши пожелания на следующую неделю</b>\n" +
                     $"{weekStart:dd.MM.yyyy} - {weekEnd:dd.MM.yyyy}\n\n" +
                     $"{preferencesText}",
                parseMode: ParseMode.Html,
                cancellationToken: cancellationToken);
        }

        private async Task ShowMainMenuAsync(long chatId, User user, CancellationToken cancellationToken)
        {
            var isAdmin = user?.Username == "adlik2033";
            var buttons = new List<KeyboardButton[]>
            {
                new[] { new KeyboardButton("📋 Регистрация") },
                new[] { new KeyboardButton("📅 Указать пожелания") },
                new[] { new KeyboardButton("👀 Мои пожелания") },
                new[] { new KeyboardButton("📊 Таблица расписания") }
            };

            if (isAdmin)
            {
                buttons.Insert(0, new[] { new KeyboardButton("👑 Админ панель") });
            }

            var keyboard = new ReplyKeyboardMarkup(buttons) { ResizeKeyboard = true };

            await _botClient.SendTextMessageAsync(
                chatId: chatId,
                text: "🏪 <b>Бот управления расписанием Burger King</b>\n\n" +
                     "Ресторан работает: <b>08:00 - 24:00</b>\n\n" +
                     "Выберите действие:",
                parseMode: ParseMode.Html,
                replyMarkup: keyboard,
                cancellationToken: cancellationToken);
        }

        private async Task StartRegistrationAsync(long chatId, string username, string fullName, CancellationToken cancellationToken)
        {
            var existingEmployee = await _context.Employees.FirstOrDefaultAsync(e => e.TelegramId == chatId, cancellationToken);

            if (existingEmployee != null)
            {
                await _botClient.SendTextMessageAsync(chatId, "✅ Вы уже зарегистрированы!", cancellationToken: cancellationToken);
                return;
            }

            var employee = new Employee
            {
                TelegramId = chatId,
                Username = username ?? "unknown",
                FullName = fullName,
                Position = "Сотрудник"
            };

            _context.Employees.Add(employee);
            await _context.SaveChangesAsync(cancellationToken);

            await _botClient.SendTextMessageAsync(
                chatId: chatId,
                text: "🎉 <b>Регистрация завершена!</b>\n\n" +
                     "Теперь вы можете указывать пожелания по сменам.",
                parseMode: ParseMode.Html,
                cancellationToken: cancellationToken);
        }

        private async Task HandleAdminCommandAsync(long chatId, User user, CancellationToken cancellationToken)
        {
            if (user?.Username == "adlik2033")
            {
                try
                {
                    await _botClient.SendTextMessageAsync(
                        chatId: chatId,
                        text: "🔄 Генерируем расписание...",
                        cancellationToken: cancellationToken);

                    var imageGenerator = new ScheduleImageGenerator();
                    var weekStart = GetCurrentWeekStart();

                    using var imageStream = await imageGenerator.GenerateScheduleImage(weekStart);

                    await _botClient.SendPhotoAsync(
                        chatId: chatId,
                        photo: InputFile.FromStream(imageStream, "schedule.png"),
                        caption: $"📊 <b>Расписание на следующую неделю</b>\n" +
                                $"{weekStart:dd.MM.yyyy} - {weekStart.AddDays(6):dd.MM.yyyy}\n\n" +
                                $"👥 Собрано пожеланий: {await GetSubmittedPreferencesCount(weekStart)}\n" +
                                $"⏰ Сгенерировано: {DateTime.Now:dd.MM.yyyy HH:mm}",
                        parseMode: ParseMode.Html,
                        cancellationToken: cancellationToken);

                    Console.WriteLine($"✅ Расписание отправлено админу {user.Username}");
                }
                catch (Exception ex)
                {
                    await _botClient.SendTextMessageAsync(
                        chatId: chatId,
                        text: $"❌ Ошибка: {ex.Message}",
                        cancellationToken: cancellationToken);
                }
            }
            else
            {
                await _botClient.SendTextMessageAsync(
                    chatId: chatId,
                    text: "❌ Эта команда только для администратора",
                    cancellationToken: cancellationToken);
            }
        }

        public async Task GenerateAndSendScheduleAsync(long chatId, CancellationToken cancellationToken)
        {
            try
            {
                var imageGenerator = new ScheduleImageGenerator();
                var weekStart = GetCurrentWeekStart();

                using var imageStream = await imageGenerator.GenerateScheduleImage(weekStart);

                await _botClient.SendPhotoAsync(
                    chatId: chatId,
                    photo: InputFile.FromStream(imageStream, "schedule.png"),
                    caption: $"📊 <b>Расписание на следующую неделю</b>\n{weekStart:dd.MM.yyyy} - {weekStart.AddDays(6):dd.MM.yyyy}",
                    parseMode: ParseMode.Html,
                    cancellationToken: cancellationToken);
            }
            catch (Exception ex)
            {
                await _botClient.SendTextMessageAsync(chatId, "❌ Не удалось сгенерировать таблицу", cancellationToken: cancellationToken);
            }
        }

        public async Task SendTextMessageToEmployeeAsync(long chatId, string text, CancellationToken cancellationToken)
        {
            try
            {
                await _botClient.SendTextMessageAsync(
                    chatId: chatId,
                    text: text,
                    parseMode: ParseMode.Html,
                    cancellationToken: cancellationToken);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Ошибка отправки сообщения: {ex.Message}");
            }
        }

        public async Task SendScheduleToAdminAsync(Stream imageStream, DateTime weekStart, CancellationToken cancellationToken)
        {
            try
            {
                await _botClient.SendPhotoAsync(
                    chatId: _adminUsername,
                    photo: InputFile.FromStream(imageStream, "schedule.png"),
                    caption: $"📊 <b>Финальное расписание на следующую неделю</b>\n" +
                            $"{weekStart:dd.MM.yyyy} - {weekStart.AddDays(6):dd.MM.yyyy}\n\n" +
                            "Сбор пожеланий закрыт ✅",
                    parseMode: ParseMode.Html,
                    cancellationToken: cancellationToken);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Ошибка отправки админу: {ex.Message}");
            }
        }

        public async Task<bool> TestBotTokenAsync()
        {
            try
            {
                var me = await _botClient.GetMeAsync();
                Console.WriteLine($"✅ Бот: @{me.Username}");
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Ошибка: {ex.Message}");
                return false;
            }
        }

        private async Task<int> GetSubmittedPreferencesCount(DateTime weekStart)
        {
            return await _context.ShiftPreferences
                .Where(p => p.WeekStart == weekStart)
                .Select(p => p.EmployeeId)
                .Distinct()
                .CountAsync();
        }

        private string GetShortDayName(DayOfWeek day)
        {
            return day switch
            {
                DayOfWeek.Monday => "Пн",
                DayOfWeek.Tuesday => "Вт",
                DayOfWeek.Wednesday => "Ср",
                DayOfWeek.Thursday => "Чт",
                DayOfWeek.Friday => "Пт",
                DayOfWeek.Saturday => "Сб",
                DayOfWeek.Sunday => "Вс",
                _ => "??"
            };
        }

        private string GetDayName(DayOfWeek day)
        {
            return day switch
            {
                DayOfWeek.Monday => "Понедельник",
                DayOfWeek.Tuesday => "Вторник",
                DayOfWeek.Wednesday => "Среда",
                DayOfWeek.Thursday => "Четверг",
                DayOfWeek.Friday => "Пятница",
                DayOfWeek.Saturday => "Суббота",
                DayOfWeek.Sunday => "Воскресенье",
                _ => "Неизвестно"
            };
        }

        private string GetPreferencesText(List<ShiftPreference> preferences)
        {
            if (!preferences.Any())
                return "❌ Пожелания не указаны";

            var text = "";
            foreach (var pref in preferences.OrderBy(p => p.Day))
            {
                var emoji = pref.PreferenceText.ToLower() switch
                {
                    "любое время" => "✅",
                    "выходной" => "❌",
                    _ => "🕐"
                };
                text += $"{emoji} {GetDayName(pref.Day)}: {pref.PreferenceText}\n";
            }
            return text;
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