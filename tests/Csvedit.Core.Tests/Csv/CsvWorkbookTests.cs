using Csvedit.Core.Csv;
using Xunit;
using static Csvedit.Core.Tests.Csv.TestCsv;

namespace Csvedit.Core.Tests.Csv;

public class CsvWorkbookTests
{
    private static readonly byte[] ZipSignature = [0x50, 0x4B, 0x03, 0x04];
    private static readonly byte[] OleSignature = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    [Fact]
    public void The_messages_say_what_the_file_is_and_why_to_open_the_csv()
    {
        Assert.Equal("The file is an Excel workbook (.xlsx) or another ZIP package, not a CSV file: open the original CSV file. "
            + "Saving a workbook as CSV from Excel can change the data unintentionally, such as dates, numbers with leading zeros and long numbers.",
            CsvFile.ZipWorkbookMessage);
        Assert.Equal("The file is an Excel 97-2003 workbook (.xls), not a CSV file: open the original CSV file. "
            + "Saving a workbook as CSV from Excel can change the data unintentionally, such as dates, numbers with leading zeros and long numbers.",
            CsvFile.OleWorkbookMessage);
    }

    [Fact]
    public void A_ZIP_signature_with_bytes_after_it_is_refused_as_a_workbook()
    {
        var check = CsvFile.DetectAndValidate(new MemoryStream([.. ZipSignature, 0x14, 0x00, 0x06, 0x00, 0x08, 0x00]));

        Assert.Equal(CsvEncoding.Utf8, check.Encoding);
        Assert.Equal(CsvFile.ZipWorkbookMessage, check.Error);
    }

    [Fact]
    public void A_file_of_exactly_the_four_ZIP_bytes_is_refused_as_a_workbook()
    {
        var check = CsvFile.DetectAndValidate(new MemoryStream(ZipSignature));

        Assert.Equal(CsvEncoding.Utf8, check.Encoding);
        Assert.Equal(CsvFile.ZipWorkbookMessage, check.Error);
    }

    [Fact]
    public void An_OLE2_signature_with_bytes_after_it_is_refused_as_an_older_workbook()
    {
        var check = CsvFile.DetectAndValidate(new MemoryStream([.. OleSignature, 0x00, 0x00, 0x00, 0x00, 0x3E, 0x00]));

        Assert.Equal(CsvEncoding.Utf8, check.Encoding);
        Assert.Equal(CsvFile.OleWorkbookMessage, check.Error);
    }

    [Fact]
    public void Text_that_starts_with_PK_but_is_not_the_signature_validates_as_CSV()
    {
        var check = CsvFile.DetectAndValidate(Stream("PK,name\r\n", CsvEncoding.Utf8));

        Assert.Equal(CsvEncoding.Utf8, check.Encoding);
        Assert.Null(check.Error);
    }
}
