using AdaptArch.Devices.Printing.Ipp;
using SharpIpp.Protocol.Models;
using Xunit;

namespace AdaptArch.Devices.UnitTests.Printing.Ipp;

public class IppValuesTests
{
    [Fact]
    public void OrNull_ReadsAnOutOfBandValueAsAbsent()
    {
        IppValue<int>? number = NoValue.Instance;
        IppValue<string[]>? list = NoValue.Instance;
        StringWithLanguage? text = NoValue.Instance;

        Assert.Null(number.OrNull());
        Assert.Null(list.OrNull());
        Assert.Null(text.OrNull());
    }

    [Fact]
    public void OrNull_ReadsAValue()
    {
        IppValue<int>? number = 0;
        StringWithLanguage? text = "label.zpl";

        Assert.Equal(0, number.OrNull());
        Assert.Equal("label.zpl", text.OrNull());
    }

    [Fact]
    public void ToIppText_LeavesANullNameOut() => Assert.Null(IppValues.ToIppText(null));

    [Fact]
    public void ToIppText_KeepsAName() => Assert.Equal("label.zpl", "label.zpl".ToIppText().OrNull());
}
