using System.Security.Cryptography;

namespace AL.Data;

/// <summary>
/// РЕГИСТРАЦИЯ В СИСТЕМЕ (решения пользователя, 24.10.2026). Оператор – тот, кто работает с программой: при запуске он входит под своим
/// логином либо регистрируется новым. Смысл – связать записи с оператором: «Объекты» и «Архив цен» помнят, кто их записал (поле
/// «Оператор»). База та же самая – регистрация данных не разделяет.
///
/// ПАРОЛЬ – ХЭШЕМ С СОЛЬЮ (выбор пользователя): в базе «pbkdf2$итерации$соль$хэш», сам пароль не хранится и по базе не узнаётся. Защитой
/// данных это не является: файл базы открывает кто угодно; регистрация – учёт, кто что записал.
/// </summary>
public static class Operators
{
    /// <summary>Включает вход, отображение оператора и контроль базы при запуске.</summary>
    public static bool SignInEnabled => false;

    public const string Table = "Операторы";
    public const string Id = "ID";
    public const string Login = "Логин";
    public const string Password = "Пароль";

    /// <summary>Поле «Оператор» в «Объектах» и «Архиве цен» – ключ «Операторов».</summary>
    public const string Column = "Оператор";

    /// <summary>Служебная ветвь «Свойств» под «Статьёй баланса» (решение пользователя): словарь – логины, правке не подлежит.</summary>
    public const string Field = "Операторы";

    internal static string CounterpartyTreeAnchor => SignInEnabled ? Field : ObjectUsage.Field;

    public static bool IsField(string? name)
        => string.Equals((name ?? string.Empty).Trim(), Field, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>Наибольшая длина логина (поле TEXT(255)).</summary>
    public const int MaxLogin = 255;

    // ==================== Текущий оператор ====================

    /// <summary>
    /// Вошедший оператор (null – никто не вошёл: тесты, запись при запуске до входа). Его ключ пишет единая точка записи объектов
    /// и места записи «Архива цен».
    /// </summary>
    public static int? CurrentId { get; set; }

    /// <summary>Логин вошедшего (для сообщений и заголовков).</summary>
    public static string CurrentLogin { get; set; } = string.Empty;

    /// <summary>Значение поля «Оператор» новой записи.</summary>
    public static object CurrentValue => CurrentId is int id ? id : DBNull.Value;

    // ==================== Хэш пароля ====================

    private const int Iterations = 100_000;

    /// <summary>Хэш пароля для записи в базу (соль – случайная).</summary>
    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password ?? string.Empty, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    /// <summary>Подходит ли пароль к хэшу из базы.</summary>
    public static bool Verify(string password, string? stored)
        => Verify(password, stored, out _);

    internal static bool Verify(string password, string? stored, out bool validRecord)
    {
        validRecord = false;
        var parts = (stored ?? string.Empty).Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2" || !int.TryParse(parts[1], out var iterations) || iterations <= 0)
        {
            return false;
        }

        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            if (salt.Length == 0 || expected.Length == 0)
            {
                return false;
            }

            var actual = Rfc2898DeriveBytes.Pbkdf2(password ?? string.Empty, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            validRecord = true;
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    internal static void LogFailedLogin(string login, string reason)
    {
        var safeLogin = new string(login.Select(c => char.IsControl(c) || c is '\u2028' or '\u2029' ? ' ' : c).ToArray());
        Services.DebugLog.Write($"вход: отказ для логина «{safeLogin}» — {reason}");
    }
}

/// <summary>Зарегистрированный оператор.</summary>
public sealed record OperatorInfo(int Id, string Login);
