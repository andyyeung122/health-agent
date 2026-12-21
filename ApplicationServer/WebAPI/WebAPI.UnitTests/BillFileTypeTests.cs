using System.Text;

namespace WebAPI.UnitTests;

public class BillFileTypeTests
{
    [Theory]
    [InlineData(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x37 }, "application/pdf")] // %PDF-1.7
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46 }, "image/jpeg")]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, "image/png")]
    public void Detect_KnownTypes(byte[] head, string expected) => Assert.Equal(expected, BillFileType.Detect(head));

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0x25, 0x50, 0x44 })]       // "%PD": cut short
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47 })] // PNG signature cut short
    [InlineData(new byte[] { 0xFF, 0xD8 })]
    public void Detect_EmptyOrTruncated_IsNull(byte[] head) => Assert.Null(BillFileType.Detect(head));

    [Theory]
    [InlineData("hello, this is a text file")]
    [InlineData("<html><script>alert(1)</script>")]
    [InlineData(" %PDF-1.7")] // the signature has to come first
    public void Detect_Text_IsNull(string text) => Assert.Null(BillFileType.Detect(Encoding.UTF8.GetBytes(text)));
}
