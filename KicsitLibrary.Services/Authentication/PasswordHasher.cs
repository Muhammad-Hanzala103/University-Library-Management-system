using System;
using System.Security.Cryptography;
using KicsitLibrary.Core.Interfaces;

namespace KicsitLibrary.Services.Authentication
{
    public class PasswordHasher : IPasswordHasher
    {
        private const int SaltSize = 16;
        private const int KeySize = 32;
        private const int Iterations = 10000;

        public string HashPassword(string password)
        {
            if (string.IsNullOrWhiteSpace(password))
                throw new ArgumentException("Password cannot be empty.", nameof(password));

            var salt = RandomNumberGenerator.GetBytes(SaltSize);
            return Convert.ToBase64String([.. salt, .. DeriveKey(password, salt)]);
        }

        public bool VerifyPassword(string password, string hashedPassword)
        {
            if (string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(hashedPassword))
                return false;

            try
            {
                var hashBytes = Convert.FromBase64String(hashedPassword);
                if (hashBytes.Length != SaltSize + KeySize)
                    return false;

                return CryptographicOperations.FixedTimeEquals(
                    hashBytes.AsSpan(SaltSize),
                    DeriveKey(password, hashBytes.AsSpan(0, SaltSize)));
            }
            catch (FormatException)
            {
                // The saved text is not a hash. Any other error is a real fault and must not look like a wrong password.
                return false;
            }
        }

        private static byte[] DeriveKey(string password, ReadOnlySpan<byte> salt) =>
            Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
    }
}
