using System.Globalization;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using MudBlazor.Extensions;

namespace Clayzor.Lib.Web.Controls.Components.Form;

/// <summary>Часы с уведомлением после штатного подтверждения выбора.</summary>
public sealed class ClayConfirmedTimeInput : MudTimePicker
{
    /// <summary>Время после завершения штатного подтверждения.</summary>
    [Parameter] public EventCallback<TimeSpan?> Submitted { get; set; }

    /// <inheritdoc />
    protected override IConverter<TimeSpan?, string?> GetDefaultConverter()
        => new ClockConverter(this, base.GetDefaultConverter());

    private sealed class ClockConverter(ClayConfirmedTimeInput picker, IConverter<TimeSpan?, string?> fallback)
        : IReversibleConverter<TimeSpan?, string?>
    {
        public string? Convert(TimeSpan? value) => fallback.Convert(value);

        public TimeSpan? ConvertBack(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;

            // The input advertises the application culture's clock format, including seconds.
            // Mud's converter accepts its own shorthand syntax but can reject that exact format.
            var text = value.Trim();
            if (DateTime.TryParseExact(text, picker.TimeFormat, picker.Culture, DateTimeStyles.None, out var time) ||
                (!picker.AmPm && DateTime.TryParseExact(text, "H:mm:ss", picker.Culture, DateTimeStyles.None, out time)))
                return time.TimeOfDay;

            return fallback.ConvertBack(value);
        }
    }

    /// <inheritdoc />
    protected override async Task SubmitAsync()
    {
        await base.SubmitAsync();
        await Submitted.InvokeAsync(Time);
    }
}
