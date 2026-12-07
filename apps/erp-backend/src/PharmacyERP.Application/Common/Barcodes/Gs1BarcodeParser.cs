namespace PharmacyERP.Application.Common.Barcodes;

/// <summary>
/// Structured result produced by <see cref="Gs1BarcodeParser.Parse"/>.
/// </summary>
public sealed record ParsedBarcodeResult(
    string RawCode,
    BarcodeFormatType Format,
    string? Gtin14,
    string? Ean13,
    string? BatchNumber,
    DateOnly? ExpiresOn,
    string? SerialNumber);

/// <summary>
/// Pure parser for Egyptian pharmaceutical packaging barcodes (EDA GS1 DataMatrix 2D,
/// parenthesized human-readable GS1 strings, raw HID-scanner FNC1/0x1D strings,
/// linear GTIN-14, and EAN-13).
/// </summary>
public static class Gs1BarcodeParser
{
    private const char GroupSeparator = '\u001D';

    public static ParsedBarcodeResult Parse(string? rawCode)
    {
        string trimmed = rawCode?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            return new ParsedBarcodeResult(trimmed, BarcodeFormatType.RAW, null, null, null, null, null);
        }

        string working = StripSymbologyIdentifier(trimmed).TrimStart(GroupSeparator);
        if (string.IsNullOrEmpty(working))
        {
            return new ParsedBarcodeResult(trimmed, BarcodeFormatType.RAW, null, null, null, null, null);
        }

        // Pure linear 14-digit GTIN-14 (checked before raw GS1 so codes starting with "01" are not misread).
        if (working.Length == 14 && IsAllDigits(working))
        {
            string? ean13 = working[0] == '0' ? working[1..] : null;
            return new ParsedBarcodeResult(trimmed, BarcodeFormatType.GTIN_14, working, ean13, null, null, null);
        }

        // Pure linear 13-digit EAN-13.
        if (working.Length == 13 && IsAllDigits(working))
        {
            return new ParsedBarcodeResult(trimmed, BarcodeFormatType.EAN_13, null, working, null, null, null);
        }

        // Parenthesized human-readable GS1: (01)06221001000446(17)270630(10)LOT26A(21)SER99
        if (working.StartsWith('('))
        {
            if (TryParseParenthesizedGs1(trimmed, working, out var parenthesizedResult))
            {
                return parenthesizedResult;
            }
        }

        // Raw HID-scanner GS1 DataMatrix / GS1-128 with optional FNC1 (0x1D) group separators.
        if (TryParseRawGs1(trimmed, working, out var rawGs1Result))
        {
            return rawGs1Result;
        }

        return new ParsedBarcodeResult(trimmed, BarcodeFormatType.RAW, null, null, null, null, null);
    }

    /// <summary>
    /// Strips optional ISO/IEC 15424 symbology identifier prefixes (<c>]d2</c>, <c>]C1</c>, <c>]E0</c>, <c>]Q3</c>).
    /// </summary>
    public static string StripSymbologyIdentifier(string code)
    {
        if (code.Length >= 3 && code[0] == ']')
        {
            string prefix = code[..3];
            if (prefix is "]d2" or "]C1" or "]E0" or "]Q3")
            {
                return code[3..];
            }
        }

        return code;
    }

    private static bool TryParseParenthesizedGs1(string rawCode, string working, out ParsedBarcodeResult result)
    {
        string? gtin14 = null;
        string? ean13 = null;
        string? batchNumber = null;
        DateOnly? expiresOn = null;
        string? serialNumber = null;

        int pos = 0;
        while (pos < working.Length)
        {
            while (pos < working.Length && working[pos] == GroupSeparator)
            {
                pos++;
            }

            if (pos >= working.Length)
            {
                break;
            }

            if (working[pos] != '(')
            {
                result = default!;
                return false;
            }

            int closeParen = working.IndexOf(')', pos + 1);
            if (closeParen < 0 || closeParen == pos + 1)
            {
                result = default!;
                return false;
            }

            string ai = working[(pos + 1)..closeParen];
            int valueStart = closeParen + 1;
            int nextMarker = working.IndexOfAny(['(', GroupSeparator], valueStart);
            int valueEnd = nextMarker >= 0 ? nextMarker : working.Length;
            string value = working[valueStart..valueEnd];

            switch (ai)
            {
                case "01":
                    if (value.Length == 14 && IsAllDigits(value))
                    {
                        gtin14 = value;
                        ean13 = value[0] == '0' ? value[1..] : null;
                    }
                    else
                    {
                        result = default!;
                        return false;
                    }
                    break;
                case "17":
                    if (value.Length == 6 && IsAllDigits(value))
                    {
                        expiresOn = TryParseGs1Date(value);
                    }
                    break;
                case "10":
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        batchNumber = value.Trim();
                    }
                    break;
                case "21":
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        serialNumber = value.Trim();
                    }
                    break;
            }

            pos = valueEnd;
        }

        if (gtin14 is null)
        {
            result = default!;
            return false;
        }

        result = new ParsedBarcodeResult(
            rawCode,
            BarcodeFormatType.GS1_DATAMATRIX,
            gtin14,
            ean13,
            batchNumber,
            expiresOn,
            serialNumber);
        return true;
    }

    private static bool TryParseRawGs1(string rawCode, string working, out ParsedBarcodeResult result)
    {
        if (working.Length < 16)
        {
            result = default!;
            return false;
        }

        string? gtin14 = null;
        string? ean13 = null;
        string? batchNumber = null;
        DateOnly? expiresOn = null;
        string? serialNumber = null;

        int pos = 0;
        while (pos < working.Length)
        {
            while (pos < working.Length && working[pos] == GroupSeparator)
            {
                pos++;
            }

            if (pos >= working.Length)
            {
                break;
            }

            if (pos + 2 > working.Length)
            {
                break;
            }

            string ai = working.Substring(pos, 2);
            if (ai == "01")
            {
                if (pos + 16 > working.Length || !IsAllDigits(working.AsSpan(pos + 2, 14)))
                {
                    result = default!;
                    return false;
                }

                gtin14 = working.Substring(pos + 2, 14);
                ean13 = gtin14[0] == '0' ? gtin14[1..] : null;
                pos += 16;
            }
            else if (ai == "17")
            {
                if (pos + 8 > working.Length || !IsAllDigits(working.AsSpan(pos + 2, 6)))
                {
                    break;
                }

                expiresOn = TryParseGs1Date(working.AsSpan(pos + 2, 6));
                pos += 8;
            }
            else if (ai is "11" or "13" or "15" or "16")
            {
                if (pos + 8 > working.Length || !IsAllDigits(working.AsSpan(pos + 2, 6)))
                {
                    break;
                }

                pos += 8;
            }
            else if (ai is "10" or "21")
            {
                int gsIndex = working.IndexOf(GroupSeparator, pos + 2);
                int endIndex = gsIndex >= 0 ? gsIndex : working.Length;
                string value = working[(pos + 2)..endIndex].Trim();

                if (ai == "10" && !string.IsNullOrEmpty(value))
                {
                    batchNumber = value;
                }
                else if (ai == "21" && !string.IsNullOrEmpty(value))
                {
                    serialNumber = value;
                }

                pos = endIndex;
            }
            else
            {
                break;
            }
        }

        if (gtin14 is null)
        {
            result = default!;
            return false;
        }

        result = new ParsedBarcodeResult(
            rawCode,
            BarcodeFormatType.GS1_DATAMATRIX,
            gtin14,
            ean13,
            batchNumber,
            expiresOn,
            serialNumber);
        return true;
    }

    private static DateOnly? TryParseGs1Date(ReadOnlySpan<char> yymmdd)
    {
        if (yymmdd.Length != 6 || !IsAllDigits(yymmdd))
        {
            return null;
        }

        int yy = int.Parse(yymmdd[..2]);
        int mm = int.Parse(yymmdd.Slice(2, 2));
        int dd = int.Parse(yymmdd.Slice(4, 2));

        if (mm is < 1 or > 12)
        {
            return null;
        }

        int year = 2000 + yy;
        int daysInMonth = DateTime.DaysInMonth(year, mm);
        // GS1 §7.12: Day "00" denotes the last calendar day of the specified month.
        int day = dd == 0 ? daysInMonth : dd;

        if (day < 1 || day > daysInMonth)
        {
            return null;
        }

        return new DateOnly(year, mm, day);
    }

    private static bool IsAllDigits(ReadOnlySpan<char> value)
    {
        foreach (char ch in value)
        {
            if (ch is < '0' or > '9')
            {
                return false;
            }
        }

        return !value.IsEmpty;
    }
}
