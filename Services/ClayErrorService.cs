using System.Data.Common;
using Clayzor.Lib.DALC;
using Microsoft.Data.SqlClient;

namespace Clayzor.Lib.Web.Controls;

/// <summary>
/// Глобальный сервис ошибок приложения. Регистрируется как Scoped.
/// Реализует <see cref="ISqlErrorHandler"/> — <see cref="Clayzor.Lib.DALC.DbManager"/> вызывает
/// <see cref="HandleSqlError"/> автоматически при любом <see cref="SqlException"/>.
/// Компонент <see cref="Components.ClayErrorBar"/> отображает баннер с детализацией.
/// </summary>
public class ClayErrorService : ISqlErrorHandler
{
    // Область сервиса — один circuit. У вложенного окна свой экземпляр панели.
    private readonly List<object> _dialogs = [];
    internal object? ActiveDialog => _dialogs.LastOrDefault();

    internal void RegisterDialog(object owner)
    {
        _dialogs.Add(owner);
        if (HasError) OnChanged?.Invoke();
    }

    internal void UnregisterDialog(object owner)
    {
        if (_dialogs.Remove(owner) && HasError) OnChanged?.Invoke();
    }

    private Exception? _exception;
    private List<string> _sensitiveValues = [];

    /// <summary>Тип, сообщение и стек исключения для раскрываемых деталей.</summary>
    public string? ExceptionDetails => _exception is null ? null : Redact(_exception.ToString(), _sensitiveValues);

    /// <summary>То же исключение уже показано в его компоненте со сведениями и повтором.</summary>
    public bool PresentedInline { get; private set; }

    /// <summary>Показывать детали операции также при сбое соединения.</summary>
    public bool HasOperationContext { get; private set; }

    /// <summary>Есть ли активная ошибка для отображения.</summary>
    public bool HasError { get; private set; }

    /// <summary>Читаемая сводка ошибки без учетных данных.</summary>
    public string ErrorMessage { get; private set; } = string.Empty;

    /// <summary>Диагностические сведения подключения без учетных данных.</summary>
    public string ConnectionString { get; private set; } = string.Empty;

    /// <summary>Подписи SQL-команд.</summary>
    public List<string> CommandLabels { get; private set; } = [];

    /// <summary>Тексты SQL-команд (с параметрами-плейсхолдерами).</summary>
    public List<string> CommandTexts { get; private set; } = [];

    /// <summary>Параметры SQL-запроса (имя, значение).</summary>
    public List<(string Name, object? Value)> Parameters { get; private set; } = [];

    /// <summary>Включён ли показ деталей (переключатель пользователя).</summary>
    public bool ShowDebug { get; set; }

    /// <summary>Является ли текущая ошибка ошибкой недоступности БД (connectivity).</summary>
    public bool IsCurrentErrorConnectivity { get; private set; }

    /// <summary>Событие изменения состояния — <see cref="Components.ClayErrorBar"/> подписывается для перерисовки.</summary>
    public event Action? OnChanged;

    /// <summary>Событие потери соединения с БД — <see cref="ClayDbReconnectService"/> подписывается для запуска переподключения.</summary>
    public event Action? OnConnectionLost;

    /// <inheritdoc />
    public void HandleSqlError(SqlException exception, string connectionString, string commandText, IReadOnlyList<(string Name, object? Value)> parameters)
    {
        _exception = exception;
        PresentedInline = false;
        HasOperationContext = true;
        _sensitiveValues = [];
        ConnectionString = SanitizeConnectionString(connectionString, _sensitiveValues);
        foreach (var (name, value) in parameters)
        {
            if (!IsSensitiveName(name) || value is null)
                continue;
            if (value is object?[] items)
            {
                foreach (var item in items)
                    AddSensitiveValue(item?.ToString(), _sensitiveValues);
            }
            else
                AddSensitiveValue(value.ToString(), _sensitiveValues);
        }
        var reason = IsPermissionDenied(exception)
            ? "Недостаточно прав для выполнения операции в базе данных."
            : GetSqlUserMessage(exception) ?? GetSqlReason(exception);
        ErrorMessage = !string.IsNullOrWhiteSpace(reason) ? Redact(reason, _sensitiveValues) :
            DbManager.IsConnectivityError(exception) ? "Нет соединения с базой данных." : "Не удалось выполнить запрос к базе данных.";
        CommandLabels = ["Запрос"];
        CommandTexts = [Redact(commandText, _sensitiveValues)];
        Parameters = parameters.Select(p => (p.Name, IsSensitiveName(p.Name) ? (object?)"***" :
            p.Value switch
            {
                string text => Redact(text, _sensitiveValues),
                object?[] items => "[" + string.Join(", ", items.Select(item => Redact(item?.ToString() ?? "NULL", _sensitiveValues))) + "]",
                _ => p.Value
            })).ToList();
        ShowDebug = false;
        HasError = true;

        // Классификация: connectivity-ошибка или обычная ошибка запроса?
        IsCurrentErrorConnectivity = DbManager.IsConnectivityError(exception);
        if (IsCurrentErrorConnectivity)
            OnConnectionLost?.Invoke();

        OnChanged?.Invoke();
    }

    /// <summary>Публикует ошибку операции, не переопределяя SQL-контекст из DbManager.</summary>
    public void ReportOperationFailure(string message, Exception exception)
    {
        if (IsSqlFailure(exception))
            return;

        if (!ReferenceEquals(_exception, exception))
        {
            _sensitiveValues = [];
            ConnectionString = string.Empty;
            CommandLabels = [];
            CommandTexts = [];
            Parameters = [];
            IsCurrentErrorConnectivity = false;
        }
        PresentedInline = false;
        _exception = exception;
        ErrorMessage = Redact(message, _sensitiveValues);
        HasError = true;
        HasOperationContext = true;
        ShowDebug = false;
        OnChanged?.Invoke();
    }

    /// <summary>Определяет SQL-отказ, в том числе внутри обёртки операции.</summary>
    public static bool IsSqlFailure(Exception error) => error switch
    {
        SqlException => true,
        AggregateException aggregate => aggregate.InnerExceptions.Any(IsSqlFailure),
        { InnerException: { } inner } => IsSqlFailure(inner),
        _ => false
    };

    /// <summary>Возвращает локальные детали несвязанного с SQL отказа. SQL остаётся в ClayErrorBar.</summary>
    public string? PresentInline(Exception exception, string connectionString = "")
    {
        if (IsSqlFailure(exception))
            return null;

        var matches = HasError && ReferenceEquals(exception, _exception);
        var sensitiveValues = matches ? _sensitiveValues : [];
        var connection = matches ? ConnectionString : SanitizeConnectionString(connectionString, sensitiveValues);
        var details = new List<string> { $"Ошибка: {Redact(exception.Message, sensitiveValues)}" };
        if (connection.Length != 0)
            details.Add($"Строка подключения: {connection}");
        if (matches)
        {
            details.AddRange(CommandTexts.Select(command => $"SQL: {command}"));
            if (Parameters.Count > 0)
                details.Add("Параметры: " + string.Join(", ", Parameters.Select(p => $"{p.Name} = {p.Value ?? "NULL"}")));
        }
        details.Add(Redact(exception.ToString(), sensitiveValues));
        if (matches)
        {
            PresentedInline = true;
            ShowDebug = false;
            OnChanged?.Invoke();
        }
        return string.Join(Environment.NewLine, details);
    }

    // The trigger's validation and the SQL Server rollback notice are separate records.
    private static string? GetSqlUserMessage(SqlException exception)
    {
        var messages = exception.Errors.Cast<SqlError>()
            .Where(error => error.Number >= 50000)
            .Select(error => error.Message.Trim())
            .Where(message => message.Length != 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return messages.Length == 0 ? null : string.Join(Environment.NewLine, messages);
    }

    // Keep SQL Server's batch/trigger termination notices in the diagnostic details.
    private static string? GetSqlReason(SqlException exception)
    {
        if (exception.Errors.Count == 0)
            return exception.Message;

        var messages = exception.Errors.Cast<SqlError>()
            .Where(error => error.Number is not (3609 or 3621))
            .Select(error => error.Message.Trim())
            .Where(message => message.Length != 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return messages.Length == 0 ? null : string.Join(Environment.NewLine, messages);
    }

    internal static string SanitizeConnectionString(string value) => SanitizeConnectionString(value, []);

    private static string SanitizeConnectionString(string value, List<string> sensitiveValues)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        try
        {
            var builder = new DbConnectionStringBuilder { ConnectionString = value };
            var safeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "server", "data source", "address", "addr", "network address", "database", "initial catalog",
                "integrated security", "trusted_connection", "encrypt", "trustservercertificate",
            };
            var changed = false;
            foreach (var key in builder.Keys.Cast<string>().ToArray())
            {
                if (safeKeys.Contains(key)) continue;
                AddSensitiveValue(builder[key]?.ToString(), sensitiveValues);
                builder[key] = "***";
                changed = true;
            }
            return changed ? builder.ConnectionString : value;
        }
        catch (ArgumentException) { return "***"; }
    }

    private static bool IsSensitiveName(string name)
    {
        // Batch diagnostics prefix parameter names with an index like [0].PIN.
        var indexEnd = name.IndexOf("].", StringComparison.Ordinal);
        if (name.StartsWith('[') && indexEnd >= 0)
            name = name[(indexEnd + 2)..];
        var key = string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant();
        if (key.StartsWith("исходный", StringComparison.Ordinal) &&
            key["исходный".Length..] is "pin" or "pin2" or "puk" or "puk2")
            return true;
        return key.Contains("password") || key.Contains("passwd") || key.Contains("парол") || key.Contains("secret") ||
            key.Contains("token") || key.Contains("apikey") || key.Contains("apicode") || key.Contains("credential") ||
            key.Contains("authorization") || key is "pwd" or "uid" or "userid" or "pin" or "pin2" or "puk" or "puk2" or "simpin" or "simpin2" or "simpuk" or "simpuk2";
    }

    private static void AddSensitiveValue(string? value, List<string> values)
    {
        if (!string.IsNullOrWhiteSpace(value) && !values.Contains(value, StringComparer.Ordinal))
            values.Add(value);
    }

    private static string Redact(string value, IEnumerable<string> secrets)
    {
        foreach (var secret in secrets.OrderByDescending(item => item.Length))
            value = value.Replace(secret, "***", StringComparison.Ordinal);
        return value;
    }

    /// <summary>Отказ SQL Server, в том числе после отката и RAISERROR на SQL Server 2008.</summary>
    public static bool IsPermissionDenied(SqlException error) =>
        error.Number is 229 or 230 || error.Number == 50000 &&
        (error.Message.StartsWith("[SQL 229] ", StringComparison.Ordinal) ||
         error.Message.StartsWith("[SQL 230] ", StringComparison.Ordinal));

    /// <summary>Есть ли у панели диагностика именно этого отказа.</summary>
    public bool IsCurrent(Exception error) => HasError && ReferenceEquals(error, _exception);

    /// <summary>После успешного повтора закрывает только ошибку этой же операции.</summary>
    public void ClearIfCurrent(Exception error)
    {
        if (ReferenceEquals(error, _exception)) Clear();
    }

    /// <summary>Скрывает баннер ошибки.</summary>
    public void Clear()
    {
        _exception = null;
        _sensitiveValues = [];
        PresentedInline = false;
        ConnectionString = string.Empty;
        CommandLabels = [];
        CommandTexts = [];
        Parameters = [];
        HasOperationContext = false;
        HasError = false;
        ErrorMessage = string.Empty;
        ShowDebug = false;
        IsCurrentErrorConnectivity = false;
        OnChanged?.Invoke();
    }
}
