namespace SchoolAdmission.Api.Domain;

// When a class takes applications. The same rule is used for applying, for joining the
// waiting list and for offering freed seats, so it is written once.
public static class AdmissionWindow
{
    // True when the class takes applications right now, by the database clock. A class with
    // no session (every class from the original POST /classes) is open until the office
    // closes it. "c" is admission_classes and "s" the left joined admission_sessions.
    public const string IsOpenSql = """
        (c.closed_at is null
         and (s.id is null or (s.status = 'PUBLISHED' and s.opens_at <= clock_timestamp() and s.closes_at > clock_timestamp())))
        """;

    // The same rule as a word the class list can show.
    public const string StateSql = """
        case when c.closed_at is not null then 'CLOSED'
             when s.id is null then 'OPEN'
             when s.status = 'CLOSED' or s.closes_at <= clock_timestamp() then 'ENDED'
             when s.status = 'DRAFT' or s.opens_at > clock_timestamp() then 'UPCOMING'
             else 'OPEN' end
        """;
}
