namespace BankingFundTransfer.API.Extensions;

public static class SensitiveDataRedactor
{
    private static readonly HashSet<string> SensitiveFieldNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "password",
        "passwordhash",
        "authorization",
        "accesstoken",
        "refreshtoken",
        "signingkey",
        "connectionstring",
        "secret",
        "token"
    };

    public static bool IsSensitiveKey(string? key)
        => !string.IsNullOrWhiteSpace(key) && SensitiveFieldNames.Contains(key.Trim());

    public static string RedactValue(string key, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return IsSensitiveKey(key) ? "[REDACTED]" : value;
    }
}
