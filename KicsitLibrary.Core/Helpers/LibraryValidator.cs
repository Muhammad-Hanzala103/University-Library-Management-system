using System;
using System.Collections.Generic;
using System.Linq;

namespace KicsitLibrary.Core.Helpers
{
    public static class LibraryValidator
    {
        public static readonly IReadOnlyList<string> Programs = new List<string>
        {
            "BSCS",
            "BSSE",
            "BSIT",
            "BSAI",
            "MCS",
            "MSCS"
        };

        public static readonly IReadOnlyList<string> Departments = new List<string>
        {
            "Computer Science",
            "Software Engineering",
            "Information Technology",
            "Artificial Intelligence",
            "Administration",
            "Library Staff"
        };

        public static string FormatCnic(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var digits = new string(raw.Where(char.IsDigit).ToArray());
            if (digits.Length > 13)
            {
                digits = digits.Substring(0, 13);
            }
            if (digits.Length == 13)
            {
                return $"{digits.Substring(0, 5)}-{digits.Substring(5, 7)}-{digits.Substring(12, 1)}";
            }
            else if (digits.Length > 5)
            {
                if (digits.Length > 12)
                {
                    return $"{digits.Substring(0, 5)}-{digits.Substring(5, 7)}-{digits.Substring(12)}";
                }
                return $"{digits.Substring(0, 5)}-{digits.Substring(5)}";
            }
            return digits;
        }

        public static bool IsCnicValid(string? cnic)
        {
            if (string.IsNullOrWhiteSpace(cnic)) return true;
            var match = System.Text.RegularExpressions.Regex.Match(cnic.Trim(), @"^\d{5}-\d{7}-\d{1}$");
            return match.Success;
        }

        public static bool IsRegistrationNumberValid(string? regNum)
        {
            if (string.IsNullOrWhiteSpace(regNum)) return false;
            return regNum.All(char.IsDigit);
        }

        private static readonly System.Text.RegularExpressions.Regex EmailPattern =
            new(@"^[a-zA-Z0-9._%+-]+@[a-zA-Z0-9-]+(\.[a-zA-Z0-9-]+)*\.[a-zA-Z]{2,}$");
        private static readonly System.Text.RegularExpressions.Regex PhonePattern =
            new(@"^\+?[0-9\s\-]{7,16}$");
        private static readonly System.Text.RegularExpressions.Regex UsernamePattern =
            new(@"^[a-zA-Z0-9._]{3,40}$");

        public static bool IsEmailValid(string? email) =>
            !string.IsNullOrWhiteSpace(email) && EmailPattern.IsMatch(email.Trim());

        public static bool IsPhoneValid(string? phone) =>
            !string.IsNullOrWhiteSpace(phone) && PhonePattern.IsMatch(phone.Trim());

        public static bool IsUsernameValid(string? username) =>
            !string.IsNullOrWhiteSpace(username) && UsernamePattern.IsMatch(username.Trim());

        /// <summary>
        /// Returns null when the password is acceptable, otherwise the reason it was rejected.
        /// </summary>
        public static string? GetPasswordProblem(string? password, int minimumLength = 8)
        {
            if (string.IsNullOrWhiteSpace(password) || password.Length < minimumLength)
            {
                return $"Password must be at least {minimumLength} characters long.";
            }

            if (!password.Any(char.IsUpper) || !password.Any(char.IsLower) || !password.Any(char.IsDigit))
            {
                return "Password must include an upper case letter, a lower case letter and a number.";
            }

            return null;
        }

        /// <summary>Keeps digits only, for phone number comparison.</summary>
        public static string DigitsOnly(string? value) =>
            new((value ?? string.Empty).Where(char.IsDigit).ToArray());
    }
}
