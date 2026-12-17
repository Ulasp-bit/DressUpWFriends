using System.Security.Cryptography;
using DressUpWFriends.Plugin.Network;

namespace DressUpWFriends.Plugin.Tests;

public class SecureChannelTests
{
    private static (SecureChannel A, SecureChannel B) Pair()
    {
        var a = new SecureChannel();
        var b = new SecureChannel();
        a.Establish(b.PublicKey);
        b.Establish(a.PublicKey);
        return (a, b);
    }

    [Fact]
    public void Both_sides_see_the_same_verification_code()
    {
        var (a, b) = Pair();
        Assert.NotNull(a.VerificationCode);
        Assert.Equal(a.VerificationCode, b.VerificationCode);
        Assert.Matches("^[A-Z2-9]{3}-[A-Z2-9]{3}$", a.VerificationCode);
    }

    [Fact]
    public void Messages_go_both_ways()
    {
        var (a, b) = Pair();
        Assert.Equal("hola", b.Decrypt(a.Encrypt("hola")));
        Assert.Equal("adiós ✨", a.Decrypt(b.Encrypt("adiós ✨")));
        Assert.Equal("otra", b.Decrypt(a.Encrypt("otra")));
    }

    [Fact]
    public void The_relay_only_sees_ciphertext()
    {
        var (a, _) = Pair();
        var sealedText = a.Encrypt("Secret Name");
        Assert.DoesNotContain("Secret", sealedText);
        Assert.NotEqual(sealedText, a.Encrypt("Secret Name")); // cada mensaje es distinto
    }

    [Fact]
    public void Tampered_messages_are_rejected()
    {
        var (a, b) = Pair();
        var bytes = Convert.FromBase64String(a.Encrypt("hola"));
        bytes[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => b.Decrypt(Convert.ToBase64String(bytes)));
    }

    [Fact]
    public void Replayed_messages_are_rejected()
    {
        var (a, b) = Pair();
        var message = a.Encrypt("vístete");
        b.Decrypt(message);
        Assert.ThrowsAny<CryptographicException>(() => b.Decrypt(message));
    }

    [Fact]
    public void A_message_bounced_back_to_its_sender_is_rejected()
    {
        var (a, _) = Pair();
        Assert.ThrowsAny<CryptographicException>(() => a.Decrypt(a.Encrypt("eco")));
    }

    [Fact]
    public void A_man_in_the_middle_changes_the_verification_code()
    {
        // El relay (malo) le da a cada uno su propia llave en vez de la del otro.
        var a = new SecureChannel();
        var b = new SecureChannel();
        var evilForA = new SecureChannel();
        var evilForB = new SecureChannel();
        a.Establish(evilForA.PublicKey);
        b.Establish(evilForB.PublicKey);
        Assert.NotEqual(a.VerificationCode, b.VerificationCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not base64!")]
    [InlineData("AAAA")]
    public void Invalid_peer_keys_are_rejected(string key) =>
        Assert.ThrowsAny<CryptographicException>(() => new SecureChannel().Establish(key));

    [Fact]
    public void Its_own_key_is_rejected()
    {
        var a = new SecureChannel();
        Assert.ThrowsAny<CryptographicException>(() => a.Establish(a.PublicKey));
    }

    [Fact]
    public void Nothing_is_sent_before_the_keys_are_exchanged()
    {
        var a = new SecureChannel();
        Assert.Throws<InvalidOperationException>(() => a.Encrypt("x"));
        Assert.Null(a.VerificationCode);
    }

    [Fact]
    public void Garbage_is_rejected()
    {
        var (_, b) = Pair();
        Assert.ThrowsAny<CryptographicException>(() => b.Decrypt("not base64!"));
        Assert.ThrowsAny<CryptographicException>(() => b.Decrypt("AAAA"));
    }

    [Fact]
    public void Identity_tags_match_inside_a_session_and_differ_between_sessions()
    {
        var (a, b) = Pair();
        Assert.Equal(a.IdentityTag("Some Name", 73), b.IdentityTag("Some Name", 73));
        Assert.NotEqual(a.IdentityTag("Some Name", 73), a.IdentityTag("Some Name", 74));
        Assert.NotEqual(a.IdentityTag("Some Name", 73), a.IdentityTag("Other Name", 73));

        var (c, _) = Pair();
        Assert.NotEqual(a.IdentityTag("Some Name", 73), c.IdentityTag("Some Name", 73));
        Assert.DoesNotContain("Some", a.IdentityTag("Some Name", 73));
    }
}
