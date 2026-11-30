using System.Data;
using Dapper;

namespace SchoolAdmission.Api.Services;

// Writes a notice for the student of a hold, in the same transaction as the event.
public class Notices
{
    public const string Held = "HELD";
    public const string TwoMinutesLeft = "TWO_MINUTES_LEFT";
    public const string Paid = "PAID";
    public const string Verified = "VERIFIED";
    public const string Rejected = "REJECTED";
    public const string Expired = "EXPIRED";
    public const string Offered = "OFFERED";

    // The text message for each notice. Guardians read Bangla, so it is in Bangla.
    public static string SmsText(string kind, string className) => kind switch
    {
        Held => $"ভর্তি ডেস্ক: {className} ক্লাসে আপনার সিট ধরে রাখা আছে। সময় শেষ হওয়ার আগে ফি দিন।",
        TwoMinutesLeft => $"ভর্তি ডেস্ক: {className} ক্লাসের ফি দেওয়ার আর দুই মিনিট বাকি।",
        Paid => $"ভর্তি ডেস্ক: {className} ক্লাসের ফি জমা হয়েছে।",
        Verified => $"ভর্তি ডেস্ক: {className} ক্লাসে আপনার ভর্তি স্কুল অফিস যাচাই করেছে।",
        Rejected => $"ভর্তি ডেস্ক: {className} ক্লাসের আবেদন স্কুল অফিস বাতিল করেছে।",
        Expired => $"ভর্তি ডেস্ক: {className} ক্লাসের সময় শেষ। সিট ছেড়ে দেওয়া হয়েছে।",
        Offered => $"ভর্তি ডেস্ক: অপেক্ষমাণ তালিকা থেকে {className} ক্লাসে আপনাকে একটি সিট দেওয়া হয়েছে।",
        _ => $"ভর্তি ডেস্ক: {className}",
    };

    public Task AddAsync(IDbConnection connection, IDbTransaction? transaction, Guid holdId, string kind) =>
        connection.ExecuteAsync("""
            insert into notices (seat_hold_id, student_birth_registration_number, kind)
            select h.id, h.student_birth_registration_number, @kind from seat_holds h where h.id = @holdId
            on conflict (seat_hold_id, kind) do nothing
            """, new { holdId, kind }, transaction);
}
