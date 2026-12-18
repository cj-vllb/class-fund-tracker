using System.Security.Cryptography;
using ClassFundTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Services;

// Group join codes: 8 characters from a CSPRNG, alphabet without 0/O/1/I/L (easy to read aloud and type).
// Used when a group is created (GroupController.Create) and when an Owner/Admin changes the code
// (DashboardController.RegenerateJoinCode), so both always produce the same kind of code.
public static class JoinCodeGenerator
{
    public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    public const int Length = 8;

    // Random (not sequential) code that does not exist yet. Groups.JoinCode also has a unique index,
    // so a code taken by a concurrent request between this check and SaveChanges fails the save
    // instead of being shared; callers that can retry do so.
    public static async Task<string> GenerateUniqueAsync(ApplicationDbContext db)
    {
        for (var i = 0; i < 10; i++)
        {
            var chars = new char[Length];
            for (var c = 0; c < chars.Length; c++)
            {
                chars[c] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
            }

            var code = new string(chars);

            if (!await db.Groups.AnyAsync(g => g.JoinCode == code))
            {
                return code;
            }
        }

        throw new InvalidOperationException("Could not generate a unique join code.");
    }
}
