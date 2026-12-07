using Clayzor.Lib.Web.Settings;

namespace Clayzor.Lib.Web.Controls.Components.Form;

/// <summary>Настройки объединённого поля <see cref="ClayDateTime"/>.</summary>
public sealed class ClayDateTimeOptions : ClayInputOptions
{
    /// <summary>Показывает поле времени рядом с датой.</summary>
    public bool ShowTime { get; set; } = true;

    /// <summary>Формат отображения даты.</summary>
    public string DateFormat { get; set; } = ClayCorporateCulture.Current?.Culture.DateTimeFormat.ShortDatePattern ?? "dd.MM.yyyy";

    /// <summary>Формат отображения времени.</summary>
    public string TimeFormat { get; set; } = ClayCorporateCulture.Current?.Culture.DateTimeFormat.LongTimePattern ?? "HH:mm:ss";

    /// <summary>Минимально допустимая дата.</summary>
    public DateTime? MinDate { get; set; }

    /// <summary>Максимально допустимая дата.</summary>
    public DateTime? MaxDate { get; set; }

    /// <summary>Разрешает ручной ввод даты и времени.</summary>
    public bool Editable { get; set; } = true;

    /// <summary>Показывает действия очистки даты и времени.</summary>
    public bool Clearable { get; set; } = true;

    /// <summary>Ключ восстановления незавершённого ввода даты.</summary>
    public string? DateDraftKey { get; set; }

    /// <summary>Ключ восстановления незавершённого ввода времени.</summary>
    public string? TimeDraftKey { get; set; }
}
