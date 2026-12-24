using System.Globalization;
using TryMe;

namespace TryMe.Tests;

public class MoneyReadTests
{
    [Theory]
    [InlineData("34 usd ke idr", 34, "USD", "IDR")]
    [InlineData("34usd to krw", 34, "USD", "KRW")]
    [InlineData("$34 ke won", 34, "USD", "KRW")]
    [InlineData("usd 34 dalam rupiah", 34, "USD", "IDR")]
    [InlineData("Rp 500.000 ke won", 500_000, "IDR", "KRW")]
    [InlineData("rp500rb ke won", 500_000, "IDR", "KRW")]
    [InlineData("1,5 jt rupiah ke usd", 1_500_000, "IDR", "USD")]
    [InlineData("50k won ke idr", 50_000, "KRW", "IDR")]
    [InlineData("100 dolar singapura ke idr", 100, "SGD", "IDR")]
    [InlineData("12,50 euro = yen", 12.5, "EUR", "JPY")]
    [InlineData("usd ke krw", 1, "USD", "KRW")] // no amount: one
    [InlineData("kurs usd ke krw", 1, "USD", "KRW")]
    [InlineData("34 us dollars to won", 34, "USD", "KRW")]
    [InlineData("100 singapore dollars in rupiah", 100, "SGD", "IDR")]
    [InlineData("20 hong kong dollars to usd", 20, "HKD", "USD")]
    [InlineData("5 pounds sterling to euros", 5, "GBP", "EUR")]
    [InlineData("2.5 million rupiah to usd", 2_500_000, "IDR", "USD")]
    [InlineData("rate usd to krw", 1, "USD", "KRW")]
    public void Reads_amount_currency_and_target(string text, double amount, string from, string to)
    {
        Assert.True(Money.TryRead(text, out MoneyQuery q));
        Assert.Equal((amount, from, to), (q.Amount, q.From, q.To));
    }

    [Theory]
    [InlineData("34 usd", 34, "USD")]
    [InlineData("50.000 won", 50_000, "KRW")]
    [InlineData("₩50.000", 50_000, "KRW")]
    [InlineData("kurs usd", 1, "USD")]
    [InlineData("250rb rupiah", 250_000, "IDR")]
    public void The_target_may_be_left_out(string text, double amount, string from)
    {
        Assert.True(Money.TryRead(text, out MoneyQuery q));
        Assert.Equal((amount, from, null), (q.Amount, q.From, q.To));
    }

    [Theory]
    [InlineData("")]
    [InlineData("usd")]            // only a word: could be the start of an app name
    [InlineData("won")]
    [InlineData("34")]
    [InlineData("chrome")]
    [InlineData("php 8")]          // a programming language, not eight pesos
    [InlineData("10 km ke mil")]
    [InlineData("34 usd ke bulan")]
    [InlineData("usd 34 krw")]
    [InlineData("2+3")]
    [InlineData("34 usd ke usd")]
    public void Leaves_other_searches_alone(string text) => Assert.False(Money.TryRead(text, out _));

    [Fact]
    public void Pasted_text_is_dropped_at_once()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(Money.TryRead(new string('a', 200_000) + " ke usd", out _));
        Assert.True(clock.ElapsedMilliseconds < 200);
    }

    [Theory]
    [InlineData("50.000", 50_000)]
    [InlineData("50,000", 50_000)]
    [InlineData("1.234.567", 1_234_567)]
    [InlineData("1.234.567,89", 1_234_567.89)]
    [InlineData("1,234,567.89", 1_234_567.89)]
    [InlineData("34.5", 34.5)]
    [InlineData("34,50", 34.5)]
    [InlineData("0.500", 0.5)]
    [InlineData("1234.567", 1234.567)]
    [InlineData("7", 7)]
    public void Knows_a_thousands_mark_from_a_decimal_mark(string text, double expected) => Assert.Equal(expected, Money.Amount(text), 9);
}

public class MoneyAnswerTests
{
    [Theory]
    [InlineData("USD", new[] { "IDR", "KRW" })]
    [InlineData("IDR", new[] { "KRW", "USD" })]
    [InlineData("KRW", new[] { "IDR", "USD" })]
    [InlineData("EUR", new[] { "IDR", "KRW" })]
    public void Without_a_target_the_two_everyday_currencies_answer(string from, string[] expected) =>
        Assert.Equal(expected, Money.Targets(new MoneyQuery(1, from, null)));

    [Fact]
    public void A_given_target_is_the_only_answer() => Assert.Equal(new[] { "JPY" }, Money.Targets(new MoneyQuery(1, "USD", "JPY")));

    [Theory]
    [InlineData(624_928.4, "IDR", "624,928 IDR", "624.928 IDR")]
    [InlineData(45_331.2, "KRW", "45,331 KRW", "45.331 KRW")]
    [InlineData(27.2041, "USD", "27.20 USD", "27,20 USD")]
    [InlineData(1234.5, "EUR", "1,234.50 EUR", "1.234,50 EUR")]
    [InlineData(12.345, "IDR", "12.35 IDR", "12,35 IDR")]                 // a small amount keeps its cents
    [InlineData(0.0000544, "USD", "0.0000544 USD", "0,0000544 USD")]      // one rupiah in dollars is not "0.00"
    public void Writes_amounts_in_the_language_of_the_program(double value, string code, string english, string indonesian)
    {
        Assert.Equal(english, Money.Format(value, code, CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal(indonesian, Money.Format(value, code, CultureInfo.GetCultureInfo("id-ID")));
    }
}

public class RateTableTests
{
    const string Ecb = """
        <?xml version="1.0" encoding="UTF-8"?>
        <gesmes:Envelope xmlns:gesmes="http://www.gesmes.org/xml/2002-08-01" xmlns="http://www.ecb.int/vocabulary/2002-08-01/eurofxref">
          <gesmes:subject>Reference rates</gesmes:subject>
          <gesmes:Sender><gesmes:name>European Central Bank</gesmes:name></gesmes:Sender>
          <Cube><Cube time='2026-12-21'>
            <Cube currency='USD' rate='1.2500'/>
            <Cube currency='IDR' rate='20000'/>
            <Cube currency='KRW' rate='1600'/>
          </Cube></Cube>
        </gesmes:Envelope>
        """;

    [Fact]
    public void Reads_the_day_and_every_rate()
    {
        RateTable t = RateTable.Parse(Ecb)!;
        Assert.Equal(new DateOnly(2026, 12, 21), t.Day);
        Assert.Equal(1.25, t.PerEuro["USD"]);
        Assert.Equal(1, t.PerEuro["EUR"]);
        Assert.Equal(4, t.PerEuro.Count);
    }

    [Theory]
    [InlineData(1, "USD", "IDR", 16_000)]
    [InlineData(16_000, "IDR", "USD", 1)]
    [InlineData(2, "EUR", "KRW", 3_200)]
    [InlineData(12.5, "KRW", "IDR", 156.25)]
    public void Converts_through_the_euro(double amount, string from, string to, double expected)
    {
        Assert.True(RateTable.Parse(Ecb)!.TryConvert(amount, from, to, out double v));
        Assert.Equal(expected, v, 6);
    }

    [Fact]
    public void A_currency_the_bank_does_not_list_gives_no_answer() => Assert.False(RateTable.Parse(Ecb)!.TryConvert(1, "USD", "JPY", out _));

    [Theory]
    [InlineData("")]
    [InlineData("<html><body>503</body></html>")]
    [InlineData("not xml at all")]
    [InlineData("<Cube><Cube time='2026-12-21'></Cube></Cube>")]
    [InlineData("<Cube><Cube time='2026-12-21'><Cube currency='USD' rate='0'/></Cube></Cube>")]
    [InlineData("<Cube><Cube time='2026-12-21'><Cube currency='USD' rate='abc'/></Cube></Cube>")]
    public void Anything_else_is_refused(string text) => Assert.Null(RateTable.Parse(text));

    [Fact]
    public void A_file_that_points_outside_itself_is_refused()
    {
        string xxe = "<?xml version='1.0'?><!DOCTYPE a [<!ENTITY x SYSTEM 'file:///c:/windows/win.ini'>]><Cube><Cube time='2026-12-21'><Cube currency='USD' rate='&x;'/></Cube></Cube>";
        Assert.Null(RateTable.Parse(xxe));
    }
}
