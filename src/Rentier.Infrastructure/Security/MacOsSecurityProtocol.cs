using System.Globalization;
using System.Text;
using Rentier.Application.Common;

namespace Rentier.Infrastructure.Security;

internal static class MacOsSecurityProtocol
{
    internal const int MaxCommandLineBytes = 4000;

    private const string AddCommandPrefix = "add-generic-password -a ";
    private const string PasswordLinePrefix = "password: ";
    private const string EmptyPasswordLine = "password:";
    private const string HexPasswordPrefix = "0x";

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static Result<string, Error> BuildAddCommandLine(string account, string key, string secret)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(secret);

        if (key.Length == 0)
            return WriteFailure("Key must not be empty.");

        if (secret.Length == 0)
            return WriteFailure("Secret must not be empty.");

        if (ContainsUnquotableCharacter(key) || ContainsUnquotableCharacter(account))
            return WriteFailure("Key contains a quote, backslash or control character.");

        var hex = Convert.ToHexString(Encoding.UTF8.GetBytes(secret));
        var line = string.Create(
            CultureInfo.InvariantCulture,
            $"{AddCommandPrefix}\"{account}\" -s \"{key}\" -U -X {hex}");

        if (Encoding.UTF8.GetByteCount(line) + 1 > MaxCommandLineBytes)
            return WriteFailure("Credential is too long for the security command line.");

        return Result<string, Error>.Success(line);
    }

    internal static Result<string, Error> ParsePassword(string output)
    {
        ArgumentNullException.ThrowIfNull(output);

        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line == EmptyPasswordLine)
                return Result<string, Error>.Success(string.Empty);

            if (!line.StartsWith(PasswordLinePrefix, StringComparison.Ordinal))
                continue;

            var value = line[PasswordLinePrefix.Length..];
            if (value.Length == 0)
                return Result<string, Error>.Success(string.Empty);

            return value.StartsWith(HexPasswordPrefix, StringComparison.Ordinal)
                ? ParseHex(value[HexPasswordPrefix.Length..])
                : ParseQuoted(value);
        }

        return ReadFailure("security output did not contain a password line.");
    }

    private static Result<string, Error> ParseQuoted(string value)
    {
        if (value.Length < 2 || value[0] != '"' || value[^1] != '"')
            return ReadFailure("security password line was not in a recognised format.");

        return Result<string, Error>.Success(value[1..^1]);
    }

    private static Result<string, Error> ParseHex(string value)
    {
        var end = 0;
        while (end < value.Length && Uri.IsHexDigit(value[end]))
            end++;

        try
        {
            var bytes = Convert.FromHexString(value[..end]);
            return Result<string, Error>.Success(StrictUtf8.GetString(bytes));
        }
        catch (FormatException)
        {
            return ReadFailure("security password was not valid hexadecimal.");
        }
        catch (DecoderFallbackException)
        {
            return ReadFailure("security password was not valid UTF-8.");
        }
    }

    private static bool ContainsUnquotableCharacter(string value) =>
        value.Any(c => c is '"' or '\\' || char.IsControl(c));

    private static Result<string, Error> WriteFailure(string message) =>
        Result<string, Error>.Failure(Error.CredentialWriteFailed(message));

    private static Result<string, Error> ReadFailure(string message) =>
        Result<string, Error>.Failure(Error.CredentialReadFailed(message));
}
