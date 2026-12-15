using SharpIpp.Protocol.Models;

namespace AdaptArch.Devices.Printing.Ipp;

/// <summary>
/// Unwraps the attribute values of <c>SharpIppNext</c>. An out-of-band value, such as
/// <c>unknown</c> or <c>no-value</c>, reads as absent, the same as an attribute that was not
/// sent: both say the printer reported nothing usable.
/// </summary>
internal static class IppValues
{
    public static T? OrNull<T>(this IppValue<T>? value)
        where T : struct => value is { IsValue: true } present ? present.Value : null;

    public static T[]? OrNull<T>(this IppValue<T[]>? value) => value is { IsValue: true } present ? present.Value : null;

    public static string? OrNull(this IppValue<string>? value) => value is { IsValue: true } present ? present.Value : null;

    public static string? OrNull(this StringWithLanguage? value) => value is { IsValue: true } present ? present.Value : null;

    // A null string converts implicitly to no-value, which a printer rejects; null leaves the attribute out.
    public static StringWithLanguage? ToIppText(this string? text) => text is null ? default(StringWithLanguage?) : new StringWithLanguage(text);
}
