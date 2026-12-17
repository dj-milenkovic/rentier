namespace Rentier.Application.Parsing;

public sealed record IbkrExchangeRate(DateOnly Date, string FromCurrency, string ToCurrency, decimal Rate);
