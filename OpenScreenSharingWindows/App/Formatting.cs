using System.Globalization;
using Io.Nekohasekai.ScreenSharing.Interop;

namespace Io.Nekohasekai.ScreenSharing.App;

public static unsafe class Formatting
{
    private const int IcuBufferOverflowError = 15;
    private const int RelativeDateTimeStyleLong = 0;
    private const int CapitalizationForMiddleOfSentence = (1 << 8) + 1;
    private const uint SortDigitsAsNumbers = 0x00000008;
    private const uint LinguisticIgnoreCase = 0x00000010;

    private enum RelativeDateTimeUnit
    {
        Year = 0,
        Month = 2,
        Week = 3,
        Day = 4,
        Hour = 5,
        Minute = 6,
        Second = 7,
    }

    public static string ByteSize(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024.0 && unit < units.Length - 1)
        {
            value /= 1024.0;
            unit++;
        }
        return unit == 0
            ? string.Create(CultureInfo.CurrentCulture, $"{bytes} B")
            : string.Create(CultureInfo.CurrentCulture, $"{value:0.#} {units[unit]}");
    }

    public static int CompareNatural(string? a, string? b)
    {
        if (ReferenceEquals(a, b))
        {
            return 0;
        }
        if (a is null)
        {
            return -1;
        }
        if (b is null)
        {
            return 1;
        }
        return Win32.CompareStringEx(
            CultureInfo.CurrentCulture.Name,
            LinguisticIgnoreCase | SortDigitsAsNumbers,
            a,
            a.Length,
            b,
            b.Length,
            0,
            0,
            0) - 2;
    }

    public static string RelativeDate(DateTimeOffset timestamp)
    {
        var now = DateTimeOffset.Now;
        var local = timestamp.ToLocalTime();
        var past = local <= now;
        var (earlier, later) = past ? (local, now) : (now, local);
        var elapsed = later - earlier;

        var months = ((later.Year - earlier.Year) * 12) + later.Month - earlier.Month;
        if (later.Day < earlier.Day || (later.Day == earlier.Day && later.TimeOfDay < earlier.TimeOfDay))
        {
            months--;
        }

        (int Value, RelativeDateTimeUnit Unit) offset = months >= 12
            ? (months / 12, RelativeDateTimeUnit.Year)
            : months >= 1
                ? (months, RelativeDateTimeUnit.Month)
                : elapsed.TotalDays >= 7
                    ? ((int)elapsed.TotalDays / 7, RelativeDateTimeUnit.Week)
                    : elapsed.TotalDays >= 1
                        ? ((int)elapsed.TotalDays, RelativeDateTimeUnit.Day)
                        : elapsed.TotalHours >= 1
                            ? ((int)elapsed.TotalHours, RelativeDateTimeUnit.Hour)
                            : elapsed.TotalMinutes >= 1
                                ? ((int)elapsed.TotalMinutes, RelativeDateTimeUnit.Minute)
                                : ((int)elapsed.TotalSeconds, RelativeDateTimeUnit.Second);

        var status = 0;
        var formatter = Win32.ureldatefmt_open(
            AppLanguage.Effective,
            0,
            RelativeDateTimeStyleLong,
            CapitalizationForMiddleOfSentence,
            &status);
        if (status > 0)
        {
            throw new InvalidOperationException($"ureldatefmt_open failed: {status}");
        }
        try
        {
            var buffer = stackalloc char[128];
            var length = Win32.ureldatefmt_format(formatter, past ? -offset.Value : offset.Value, (int)offset.Unit, buffer, 128, &status);
            if (status > 0)
            {
                throw new InvalidOperationException($"ureldatefmt_format failed: {status}");
            }
            return new string(buffer, 0, length);
        }
        finally
        {
            Win32.ureldatefmt_close(formatter);
        }
    }

    public static string List(string[] items)
    {
        var status = 0;
        var formatter = Win32.ulistfmt_open(AppLanguage.Effective, &status);
        if (status > 0)
        {
            throw new InvalidOperationException($"ulistfmt_open failed: {status}");
        }
        try
        {
            var lengths = items.Select(item => item.Length).ToArray();
            fixed (char* text = string.Concat(items))
            fixed (int* lengthsPointer = lengths)
            {
                var strings = stackalloc char*[items.Length];
                var offset = 0;
                for (var index = 0; index < items.Length; index++)
                {
                    strings[index] = text + offset;
                    offset += lengths[index];
                }
                var length = Win32.ulistfmt_format(formatter, strings, lengthsPointer, items.Length, null, 0, &status);
                if (status == IcuBufferOverflowError)
                {
                    status = 0;
                }
                if (status > 0)
                {
                    throw new InvalidOperationException($"ulistfmt_format failed: {status}");
                }
                var result = new char[length];
                fixed (char* resultPointer = result)
                {
                    Win32.ulistfmt_format(formatter, strings, lengthsPointer, items.Length, resultPointer, length, &status);
                }
                if (status > 0)
                {
                    throw new InvalidOperationException($"ulistfmt_format failed: {status}");
                }
                return new string(result);
            }
        }
        finally
        {
            Win32.ulistfmt_close(formatter);
        }
    }
}
