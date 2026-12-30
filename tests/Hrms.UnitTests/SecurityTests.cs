using System.Net;
using Hrms.Accounts;
using Hrms.Platform;
using Microsoft.Extensions.Configuration;

namespace Hrms.UnitTests;

public class SecurityTests
{
    // The key and the codes of RFC 6238, appendix B, with six of its eight digits.
    [Theory]
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1234567890, "005924")]
    [InlineData(20000000000, "353130")]
    public void The_codes_are_those_of_the_standard(long seconds, string code)
    {
        const string key = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        var now = DateTimeOffset.FromUnixTimeSeconds(seconds);
        Assert.Equal(code, OneTimeCode.At(key, now));
        var step = OneTimeCode.Match(key, code, now.AddSeconds(25), 0);
        Assert.Equal(seconds / 30, step);
        Assert.Null(OneTimeCode.Match(key, code, now, step!.Value)); // not a second time
        Assert.Null(OneTimeCode.Match(key, code, now.AddMinutes(2), 0));
        Assert.Null(OneTimeCode.Match(key, "", now, 0));
    }

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("2606:4700::1111", true)]
    [InlineData("172.15.0.1", true)]
    [InlineData("172.32.0.1", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.16.0.1", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("198.18.0.1", false)]
    [InlineData("192.0.2.1", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("64:ff9b::a00:1", false)]
    [InlineData("2002:a00:1::", false)]
    [InlineData("2001::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fd00::1", false)]
    public void An_address_inside_a_private_network_is_known(string address, bool isPublic) => Assert.Equal(isPublic, Outside.IsPublic(IPAddress.Parse(address)));

    [Fact]
    public void A_locked_secret_opens_only_with_its_key_for_its_purpose_and_unchanged()
    {
        static SecretBox Box(byte seed) => new(new ConfigurationBuilder().AddInMemoryCollection([new("Secrets:Key", Convert.ToBase64String(Enumerable.Repeat(seed, 32).ToArray()))]).Build());
        var box = Box(1);
        var locked = box.Seal("গোপন", "a");
        Assert.Equal("গোপন", box.Open(locked, "a"));
        Assert.NotEqual(locked, box.Seal("গোপন", "a"));
        Assert.Null(box.Open(locked, "b"));
        Assert.Null(Box(2).Open(locked, "a"));
        Assert.Null(box.Open((locked[0] == 'A' ? "B" : "A") + locked[1..], "a"));
        Assert.Null(box.Open("not base64!", "a"));
        Assert.Null(box.Open(null, "a"));
    }

    [Fact]
    public void Every_right_of_an_own_role_names_a_fixed_role() =>
        Assert.All(Areas.All, a => Assert.All(a.Roles, r => { Assert.Contains(r, Roles.All); Assert.NotEqual(Roles.Administrator, r); }));
}
