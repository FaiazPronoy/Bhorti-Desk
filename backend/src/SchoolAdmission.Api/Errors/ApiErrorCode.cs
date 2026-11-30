namespace SchoolAdmission.Api.Errors;

// The "code" field of every error body. The frontend shows a message for each one.
public static class ApiErrorCode
{
    public const string InvalidRequest = "INVALID_REQUEST";
    public const string StudentIdRequired = "STUDENT_ID_REQUIRED";
    public const string StudentIdInvalid = "STUDENT_ID_INVALID";
    public const string ClassNotFound = "CLASS_NOT_FOUND";
    public const string HoldNotFound = "HOLD_NOT_FOUND";
    public const string ClassFull = "CLASS_FULL";
    public const string AlreadyApplied = "ALREADY_APPLIED";
    public const string HoldNotOwned = "HOLD_NOT_OWNED";
    public const string HoldExpired = "HOLD_EXPIRED";
    public const string HoldCancelled = "HOLD_CANCELLED";
    public const string HoldAlreadyConfirmed = "HOLD_ALREADY_CONFIRMED";
    public const string NotFound = "NOT_FOUND";
    public const string MethodNotAllowed = "METHOD_NOT_ALLOWED";
    public const string ServerBusy = "SERVER_BUSY";
    public const string InternalError = "INTERNAL_ERROR";

    // Accounts and sign-in.
    public const string SignInRequired = "SIGN_IN_REQUIRED";
    public const string NotAllowed = "NOT_ALLOWED";
    public const string CsrfRequired = "CSRF_REQUIRED";
    public const string PhoneInvalid = "PHONE_INVALID";
    public const string OtpWrong = "OTP_WRONG";
    public const string OtpTooSoon = "OTP_TOO_SOON";
    public const string OtpTooMany = "OTP_TOO_MANY";
    public const string LoginFailed = "LOGIN_FAILED";
    public const string StudentNotYours = "STUDENT_NOT_YOURS";
    public const string StudentTaken = "STUDENT_TAKEN";
    public const string StudentInUse = "STUDENT_IN_USE";
    public const string StaffExists = "STAFF_EXISTS";
    public const string StaffNotFound = "STAFF_NOT_FOUND";
    public const string PasswordWrong = "PASSWORD_WRONG";
    public const string DemoLocked = "DEMO_LOCKED";
    public const string RateLimited = "RATE_LIMITED";
    public const string TooManyHolds = "TOO_MANY_HOLDS";
    public const string Cooldown = "APPLY_COOLDOWN";

    // The admission season.
    public const string SessionNotFound = "SESSION_NOT_FOUND";
    public const string SessionNotOpen = "SESSION_NOT_OPEN";
    public const string SessionAlreadyPublished = "SESSION_ALREADY_PUBLISHED";
    public const string DocumentNotFound = "DOCUMENT_NOT_FOUND";
    public const string PaymentNotFound = "PAYMENT_NOT_FOUND";
    public const string PaymentKeyReused = "PAYMENT_KEY_REUSED";
    public const string BadSignature = "BAD_SIGNATURE";
    public const string AlreadyReviewed = "ALREADY_REVIEWED";
    public const string NotPaidYet = "NOT_PAID_YET";
    public const string SeatsStillFree = "SEATS_STILL_FREE";
    public const string AlreadyWaiting = "ALREADY_WAITING";
    public const string SlipInvalid = "SLIP_INVALID";
    public const string DetailsRequired = "DETAILS_REQUIRED";
    public const string PaymentRequired = "PAYMENT_REQUIRED";
    public const string ApplicationIncomplete = "APPLICATION_INCOMPLETE";
}
