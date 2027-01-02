using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Parsing;

namespace Rentier.Infrastructure.Tests.Parsers;

/// <summary>
/// Issue #254: hostile and unusual statement shapes through the real parser and the Domain rule, for an
/// importer that expects <c>U0000001</c>. All ids are synthetic.
/// </summary>
[Trait("Category", "Unit")]
public sealed class StatementAccountCheckTests
{
    private const string EXPECTED_ACCOUNT = "U0000001";
    private const string ACCOUNT_ROW = "Account Information,Data,Account,";
    private const string INCOME =
        "Dividends,Header,Currency,Date,Description,Amount\n" +
        "Dividends,Data,USD,2024-03-01,\"ACME(US0000000001) Cash Dividend\",100.00\n";

    private static Task<AccountCheck> CheckAsync(string csv) => CheckAsync(Encoding.UTF8.GetBytes(csv));

    private static async Task<AccountCheck> CheckAsync(byte[] csv)
    {
        await using var stream = new MemoryStream(csv);
        var result = await new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance)
            .ParseAsync(stream, TestContext.Current.CancellationToken);
        return ExpectedAccounts.Parse(EXPECTED_ACCOUNT)
            .Check(result.Value.AccountIds, result.Value.UnreadableAccountRows.Count > 0);
    }

    [Theory]
    [InlineData(ACCOUNT_ROW + "U***0001\n" + INCOME)]
    [InlineData(ACCOUNT_ROW + "U***0001\r\n" + INCOME)]
    [InlineData("\uFEFF" + ACCOUNT_ROW + "U***0001\n" + INCOME)]
    [InlineData("\"Account Information\",\"Data\",\"Account\",\"U***0001\"\n" + INCOME)]
    [InlineData("ACCOUNT INFORMATION,DATA,ACCOUNT,u***0001\n" + INCOME)]
    [InlineData(ACCOUNT_ROW + "\t U***0001 \t\n" + INCOME)]
    [InlineData(ACCOUNT_ROW + "\u00A0U***0001\u00A0\n" + INCOME)]
    [InlineData(ACCOUNT_ROW + "U***0001,,,\n" + INCOME)]
    [InlineData(INCOME + ACCOUNT_ROW + "U***0001\n")]
    public async Task Check_ExpectedAccountInUnusualShape_ReturnsAccepted(string csv)
    {
        (await CheckAsync(csv)).Should().Be(AccountCheck.Accepted);
    }

    [Theory]
    [InlineData("\uFEFF" + ACCOUNT_ROW + "U0000002\n" + ACCOUNT_ROW + "U0000001\n" + INCOME)]
    [InlineData("\"Account Information\",\"Data\",\"Account\",\"U***0002\"\n" + INCOME)]
    [InlineData("ACCOUNT INFORMATION,DATA,ACCOUNT,U0000002\n" + INCOME)]
    [InlineData(INCOME + ACCOUNT_ROW + "U***0002\n")]
    [InlineData(ACCOUNT_ROW + "U***0001\n" + INCOME + "Account Information,Header,Field Name,Field Value\n" + ACCOUNT_ROW + "U***0002\n")]
    [InlineData(ACCOUNT_ROW + "\"U0000001\nU0000002\"\n" + INCOME)]
    [InlineData(ACCOUNT_ROW + "U0000001-02\n" + INCOME)]
    [InlineData(ACCOUNT_ROW + "U10000001\n" + INCOME)]
    [InlineData(ACCOUNT_ROW + "D***0001\n" + INCOME)]
    [InlineData(ACCOUNT_ROW + "DF***0001\n" + INCOME)]
    public async Task Check_OtherAccountInUnusualShape_ReturnsMismatch(string csv)
    {
        (await CheckAsync(csv)).Should().Be(AccountCheck.Mismatch);
    }

    [Theory]
    [InlineData("U\u2217\u2217\u22170001")]
    [InlineData("U\uFF0A\uFF0A\uFF0A0001")]
    [InlineData("\uFF35***0001")]
    [InlineData("\u054D***0001")]
    [InlineData("U***\uFF10\uFF10\uFF10\uFF11")]
    [InlineData("U000\u200B0001")]
    [InlineData("U1***0001")]
    [InlineData("U0000001\u00B2")]
    [InlineData("U0000001\u2460")]
    public async Task Check_LookAlikeCharacters_ReturnsMissing(string account)
    {
        (await CheckAsync(ACCOUNT_ROW + account + "\n" + INCOME)).Should().Be(AccountCheck.Missing);
    }

    [Theory]
    [InlineData("utf-16")]
    [InlineData("utf-16BE")]
    [InlineData("utf-32")]
    public async Task Check_OtherAccountInUnicodeFile_ReturnsMismatch(string encodingName)
    {
        var encoding = Encoding.GetEncoding(encodingName);
        byte[] csv = [.. encoding.GetPreamble(), .. encoding.GetBytes(ACCOUNT_ROW + "U***0002\n" + INCOME)];

        (await CheckAsync(csv)).Should().Be(AccountCheck.Mismatch);
    }
}
