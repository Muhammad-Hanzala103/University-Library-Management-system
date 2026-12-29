using KicsitLibrary.Services.Authentication;
using Xunit;

namespace KicsitLibrary.Tests;

public class PasswordHasherTests
{
    [Fact]
    public void SavedPasswords_StayValid()
    {
        // Made outside the application with PBKDF2, SHA 256, 10,000 rounds, 16 bytes of salt and a key of 32 bytes.
        const string saved = "AAECAwQFBgcICQoLDA0OD7KRIF/7FnNiN9M9EIN9zR9zaUBxS9yAHZNC6bT1iCsQ";
        var hasher = new PasswordHasher();

        Assert.True(hasher.VerifyPassword("Library Pass 1", saved));
        Assert.False(hasher.VerifyPassword("Library Pass 2", saved));
    }

    [Fact]
    public void NewPasswords_HaveTheirOwnSalt()
    {
        var hasher = new PasswordHasher();
        var first = hasher.HashPassword("Library Pass 1");

        Assert.NotEqual(first, hasher.HashPassword("Library Pass 1"));
        Assert.Equal(48, Convert.FromBase64String(first).Length);
        Assert.True(hasher.VerifyPassword("Library Pass 1", first));
        Assert.False(hasher.VerifyPassword("Library Pass 1", "not a hash"));
    }
}
