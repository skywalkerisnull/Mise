using System.Buffers.Text;
using System.Security.Cryptography;
using Mise.Server.Notifications;

namespace Mise.UnitTests.Notifications;

public class PushEndpointsTests
{
    private static readonly string Key = Base64Url.EncodeToString([0x04, .. RandomNumberGenerator.GetBytes(64)]);
    private static readonly string Auth = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));

    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc:def")]
    [InlineData("https://web.push.apple.com/QGx1c2VyLWlk")]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/gAAAA")]
    [InlineData("https://wns2-par02p.notify.windows.com/w/?token=x")]
    public void The_push_services_browsers_use_are_taken(string endpoint) => Assert.Empty(PushEndpoints.Problems(endpoint, Key, Auth));

    [Theory]
    [InlineData("http://fcm.googleapis.com/fcm/send/abc")]          // not https
    [InlineData("https://localhost/push")]
    [InlineData("https://127.0.0.1/push")]
    [InlineData("https://10.0.0.5/push")]
    [InlineData("https://192.168.1.20/push")]
    [InlineData("https://[::1]/push")]
    [InlineData("https://[fd00::1]/push")]
    [InlineData("https://nas/push")]                                // a bare name on the home network
    [InlineData("https://router.lan/push")]
    [InlineData("https://nas.local/push")]
    [InlineData("https://postgres.home.arpa/push")]
    [InlineData("https://fcm.googleapis.com:8443/push")]            // not the push service's port
    [InlineData("https://user:pass@fcm.googleapis.com/push")]
    [InlineData("file:///etc/passwd")]
    [InlineData("not a url")]
    [InlineData("")]
    public void An_endpoint_on_the_home_network_or_not_https_is_refused(string endpoint) =>
        Assert.True(PushEndpoints.Problems(endpoint, Key, Auth).ContainsKey("endpoint"), endpoint);

    [Fact]
    public void The_keys_must_be_what_a_browser_gives()
    {
        const string endpoint = "https://fcm.googleapis.com/fcm/send/abc";
        Assert.Contains("p256dh", PushEndpoints.Problems(endpoint, "short", Auth).Keys);
        Assert.Contains("p256dh", PushEndpoints.Problems(endpoint, Base64Url.EncodeToString(new byte[65]), Auth).Keys); // not a point
        Assert.Contains("auth", PushEndpoints.Problems(endpoint, Key, Base64Url.EncodeToString(new byte[8])).Keys);
        Assert.Contains("auth", PushEndpoints.Problems(endpoint, Key, "!!not base64!!").Keys);
        // Padded, as some browsers send it.
        Assert.Empty(PushEndpoints.Problems(endpoint, Key + "=", Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).Replace('+', '-').Replace('/', '_')));
    }

    [Theory]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 17_4 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.4 Mobile/15E148 Safari/604.1", "iPhone")]
    [InlineData("Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0 Mobile Safari/537.36", "Android · Chrome")]
    [InlineData("Mozilla/5.0 (Macintosh; Intel Mac OS X 14_5) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.5 Safari/605.1.15", "Mac · Safari")]
    [InlineData(null, "fcm.googleapis.com")]
    public void A_device_is_named_from_its_browser(string? userAgent, string label) =>
        Assert.Equal(label, PushEndpoints.LabelFor(userAgent, "https://fcm.googleapis.com/fcm/send/abc"));
}
