using System.Text;
using System.Text.Json;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Desktop.Services;
using KicsitLibrary.Services.Authentication;
using KicsitLibrary.Services.Logging;
using KicsitLibrary.Services.Runtime;

namespace KicsitLibrary.Tests;

public sealed class HelperTests
{
    // ------------------------------------------------------------ financial year
    [Theory]
    [InlineData("2026-06-30", "2025-2026")]
    [InlineData("2026-07-01", "2026-2027")]
    public void FinancialYear_ChangesOnTheFirstOfJuly(string date, string expected) =>
        Assert.Equal(expected, FinancialYearState.GetFinancialYear(DateTime.Parse(date)));

    [Fact]
    public void FinancialYear_RangeIsInclusive_AndInvalidLabelsAreRefused()
    {
        Assert.True(FinancialYearState.TryGetRange("2026-2027", out var start, out var end));
        Assert.Equal((new DateTime(2026, 7, 1), new DateTime(2027, 6, 30)), (start, end));
        Assert.False(FinancialYearState.TryGetRange("2026-2028", out _, out _));
        Assert.False(FinancialYearState.TryGetRange("All years", out _, out _));
        Assert.Contains(FinancialYearState.GetCurrentFinancialYear(), FinancialYearState.GetSelectableYears());
    }

    // ------------------------------------------------------------ input checks
    [Theory]
    [InlineData("3730112345671", "37301-1234567-1")]
    [InlineData("37301", "37301")]
    [InlineData("37301abc1", "37301-1")]
    public void Cnic_IsFormattedWhileTyping(string typed, string expected) =>
        Assert.Equal(expected, LibraryValidator.FormatCnic(typed));

    [Theory]
    [InlineData("Library2026", true)]
    [InlineData("library2026", false)]
    [InlineData("LIBRARY2026", false)]
    [InlineData("LibraryOnly", false)]
    [InlineData("Lib1", false)]
    [InlineData(null, false)]
    public void PasswordPolicy_NamesTheProblem(string? password, bool isValid) =>
        Assert.Equal(isValid, LibraryValidator.GetPasswordProblem(password) == null);

    // ------------------------------------------------------------ reset link
    [Fact]
    public void ResetLink_RoundTrips_AndRefusesOtherLinks()
    {
        var link = new PasswordResetLink("user name&x", "ABCD-EFGH-JKMN");
        Assert.True(PasswordResetLink.TryParse($"\"{link}\"", out var parsed));
        Assert.Equal(link, parsed);
        Assert.False(PasswordResetLink.TryParse("https://password-reset?account=a&code=b", out _));
        Assert.False(PasswordResetLink.TryParse("ilmokutub://other?account=a&code=b", out _));
        Assert.False(PasswordResetLink.TryParse("ilmokutub://password-reset?account=a", out _));
        Assert.False(PasswordResetLink.TryParse(null, out _));
    }

    [Fact]
    public void OneTimeCodes_AreWellFormedAndForgiving()
    {
        Assert.Matches("^[0-9]{6}$", OneTimeCode.CreateNumeric());
        var code = OneTimeCode.CreateGrouped(3);
        Assert.Matches("^[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}$", code);
        Assert.Equal(OneTimeCode.Normalize(code), OneTimeCode.Normalize($" {code.Replace('-', ' ').ToLowerInvariant()} "));
        Assert.Null(LibraryValidator.GetPasswordProblem(OneTimeCode.CreateTemporaryPassword()));
    }

    // ------------------------------------------------------------ log files
    [Theory]
    [InlineData("password=Secret1! for user", "Secret1!")]
    [InlineData("SmtpPassword: hunter2", "hunter2")]
    [InlineData("access token abc token=eyJhbGciOi", "eyJhbGciOi")]
    [InlineData("reset code: ABCD-EFGH-JKMN", "ABCD-EFGH-JKMN")]
    [InlineData("open ilmokutub://password-reset?account=a&code=b", "account=a")]
    [InlineData("mail to someone@example.com", "someone@example.com")]
    [InlineData("member 37301-1234567-1", "37301-1234567-1")]
    public void LogSanitizer_RemovesSecretsAndPersonalData(string line, string secret) =>
        Assert.DoesNotContain(secret, LogSanitizer.Clean(line));

    [Fact]
    public void LogSanitizer_KeepsOrdinaryText() =>
        Assert.Equal("Book ACC-00001 was returned.", LogSanitizer.Clean("Book ACC-00001 was returned."));

    // ------------------------------------------------------------ place of the database
    [Fact]
    public void Database_LiesBesideTheProgram_UnlessThatFolderCannotBeWritten()
    {
        var folder = Directory.CreateTempSubdirectory("kicsit-path-").FullName;
        try
        {
            var userData = Path.Combine(folder, "user");
            Assert.Equal(Path.Combine(folder, "a.db"), StartupDatabasePathResolver.ResolveRelativePath("a.db", folder, userData));
            Assert.Empty(Directory.GetFiles(folder));

            // A folder below a file can never be created, like a program folder without write access.
            var file = Path.Combine(folder, "file");
            File.WriteAllText(file, string.Empty);
            Assert.Equal(
                Path.Combine(userData, "a.db"),
                StartupDatabasePathResolver.ResolveRelativePath("a.db", Path.Combine(file, "program"), userData));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // ------------------------------------------------------------ Google identity
    [Fact]
    public void GoogleIdentity_IsAcceptedOnlyForThisRequest()
    {
        var now = DateTimeOffset.UtcNow;
        string Token(string audience = "client", string nonce = "nonce", string issuer = "https://accounts.google.com", int minutes = 5)
        {
            var payload = JsonSerializer.Serialize(new
            {
                iss = issuer,
                aud = audience,
                nonce,
                sub = "123",
                email = "a@test.invalid",
                email_verified = true,
                exp = now.AddMinutes(minutes).ToUnixTimeSeconds()
            });
            return $"e30.{Convert.ToBase64String(Encoding.UTF8.GetBytes(payload)).TrimEnd('=').Replace('+', '-').Replace('/', '_')}.x";
        }

        var identity = ExternalLoginService.ReadGoogleIdentity(Token(), "client", "nonce", now);
        Assert.Equal(("123", true), (identity.Subject, identity.IsEmailVerified));
        foreach (var token in new[] { Token(audience: "other"), Token(nonce: "old"), Token(issuer: "https://evil.example"), Token(minutes: -1), "broken", null })
        {
            Assert.Throws<InvalidOperationException>(() => ExternalLoginService.ReadGoogleIdentity(token, "client", "nonce", now));
        }
    }

    // ------------------------------------------------------------ desktop helpers without WPF
    [Fact]
    public void Navigation_OpensAllowedViewsOnly()
    {
        var navigation = new NavigationService();
        var opened = new List<(string, object?)>();
        var denied = new List<string>();
        navigation.NavigationChanged += (name, parameter) => opened.Add((name, parameter));
        navigation.NavigationDenied += denied.Add;
        navigation.SetAllowedViews(["Dashboard", "Fines"]);

        Assert.True(navigation.NavigateTo("Fines", 7));
        Assert.False(navigation.NavigateTo("Settings"));
        Assert.Equal([("Fines", (object?)7)], opened);
        Assert.Equal(["Settings"], denied);
        Assert.False(navigation.CanNavigateTo("Settings"));

        navigation.SetAllowedViews([]);
        Assert.False(navigation.NavigateTo("Fines"));
    }

    [Theory]
    [InlineData("UnderReview", "Under review")]
    [InlineData("SmtpNotConfigured", "SMTP not configured")]
    [InlineData("TwoFactorOtp", "Two factor OTP")]
    [InlineData("", "")]
    public void Labels_TurnStoredNamesIntoWords(string name, string expected) =>
        Assert.Equal(expected, Labels.Split(name));
}
