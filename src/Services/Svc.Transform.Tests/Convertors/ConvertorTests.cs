namespace Svc.Transform.Tests.Convertors;

public class ConvertorTests
{
    #region Methods

    [Fact]
    public void Convertor()
    {
        var c = new ValueFormatter();

        c.Convert(null!, null).ShouldBe("");
        c.Convert(null!, 123456).ShouldBe("123,456");
        c.Convert(null!, 1234.56m).ShouldBe("1,234.56");
        c.Convert(null!, DateTime.Now).ShouldContain(DateTime.Now.ToString("dd/MM/yyyy", CultureInfo.CurrentCulture));
        c.Convert(null!, DateTimeOffset.Now)
            .ShouldContain(DateTime.Now.ToString("dd/MM/yyyy", CultureInfo.CurrentCulture));
        c.Convert(null!, true).ShouldBe("Yes");
        c.Convert(null!, false).ShouldBe("No");
        c.Convert(null!, 123456L).ShouldBe("123,456");
        c.Convert(null!, 123456.78d).ShouldBe("123,456.78");
        c.Convert(null!, (float)123456.70).ShouldBe("123,456.70");
    }

    [Theory]
    [InlineData(14, 30, 0, "01/01/2027 14.30.00")]
    [InlineData(0, 15, 0, "01/01/2027 00.15.00")]
    [InlineData(9, 5, 7, "01/01/2027 09.05.07")]
    [InlineData(12, 0, 0, "01/01/2027 12.00.00")]
    public void DefaultDateFormat_DateTime_RendersTwentyFourHourClock(int hour, int minute, int second, string expected)
    {
        new ValueFormatter().Convert(null!, new DateTime(2027, 1, 1, hour, minute, second)).ShouldBe(expected);
    }

    [Fact]
    public void DefaultDateFormat_DateTimeOffset_RendersTwentyFourHourClockWithoutOffsetConversion()
    {
        var value = new DateTimeOffset(2027, 1, 1, 23, 59, 59, TimeSpan.FromHours(8));

        new ValueFormatter().Convert(null!, value).ShouldBe("01/01/2027 23.59.59");
    }

    [Fact]
    public void CallerSetDateFormat_Wins()
    {
        var c = new ValueFormatter { DateFormat = "yyyy-MM-dd" };

        c.Convert(null!, new DateTime(2027, 1, 1, 14, 30, 0)).ShouldBe("2027-01-01");
    }

    #endregion
}