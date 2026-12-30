using System.Text;
using Hrms.Administration;
using Hrms.Contracts;
using MimeKit;

namespace Hrms.UnitTests;

public class EmailFileTests
{
    private static IncomingEmail Read(string text) => EmailFile.Read(MimeMessage.Load(new MemoryStream(Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\r\n")))), "number");

    [Fact]
    public void Words_and_files_are_read()
    {
        var email = Read("""
            From: Somebody <somebody@example.com>
            Message-ID: <1@example.com>
            Subject: =?utf-8?B?4Kab4KeB4Kaf4Ka/?=
            MIME-Version: 1.0
            Content-Type: multipart/mixed; boundary=b

            --b
            Content-Type: text/html; charset=utf-8

            <style>p { color: red }</style><p>One &amp; two</p><p>Three</p>
            --b
            Content-Type: application/pdf
            Content-Disposition: attachment; filename=slip.pdf
            Content-Transfer-Encoding: base64

            JVBERg==
            --b--
            """);
        Assert.Equal(("1@example.com", "somebody@example.com", "ছুটি", "One & two\nThree", false), (email.Id, email.From, email.Subject, email.Text.Trim(), email.IsAutomatic));
        var file = Assert.Single(email.Files);
        Assert.Equal(("slip.pdf", "%PDF"), (file.Name, Encoding.ASCII.GetString(file.Content)));
    }

    [Theory]
    [InlineData("Auto-Submitted: auto-replied", true)]
    [InlineData("Auto-Submitted: no", false)]
    [InlineData("Precedence: bulk", true)]
    [InlineData("List-Id: <news.example.com>", true)]
    [InlineData("X-Other: list", false)]
    public void Machines_are_known_by_their_headers(string header, bool isAutomatic)
    {
        var email = Read($"From: a@example.com\n{header}\n\nHello");
        Assert.Equal((isAutomatic, "number"), (email.IsAutomatic, email.Id));
    }
}
