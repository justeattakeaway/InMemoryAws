using System.Net;

namespace InMemoryAws.Iam;

/// <summary>The errors IAM answers, with their wire codes and statuses.</summary>
internal static class IamErrors
{
    public static AwsServiceException NoSuchEntity(string message) =>
        new(message) { ErrorCode = "NoSuchEntity", StatusCode = HttpStatusCode.NotFound };

    public static AwsServiceException AlreadyExists(string message) =>
        new(message) { ErrorCode = "EntityAlreadyExists", StatusCode = HttpStatusCode.Conflict };

    public static AwsServiceException DeleteConflict(string message) =>
        new(message) { ErrorCode = "DeleteConflict", StatusCode = HttpStatusCode.Conflict };

    public static AwsServiceException LimitExceeded(string message) =>
        new(message) { ErrorCode = "LimitExceeded", StatusCode = HttpStatusCode.Conflict };

    /// <summary>One of the account's quotas is used up.</summary>
    public static AwsServiceException QuotaExceeded(string quota, int limit) =>
        LimitExceeded($"Cannot exceed quota for {quota}: {limit.ToString(CultureInfo.InvariantCulture)}");

    public static AwsServiceException InvalidInput(string message) => new(message) { ErrorCode = "InvalidInput" };

    public static AwsServiceException Validation(string message) => new(message) { ErrorCode = "ValidationError" };

    public static AwsServiceException MalformedPolicy(string message) => new(message) { ErrorCode = "MalformedPolicyDocument" };

    public static AwsServiceException PolicyNotAttachable(string message) => new(message) { ErrorCode = "PolicyNotAttachable" };

    public static AwsServiceException UnmodifiableEntity(string message) => new(message) { ErrorCode = "UnmodifiableEntity" };

    /// <summary>A denial by the caller's policies, which points at a page about it (and an API the cloud doesn't serve).</summary>
    public static AwsServiceException AccessDeniedWithDetails(string message)
    {
        var id = IamIds.NewAuthorizationId();
        return AccessDenied(
            $"{message}. Go to https://us-east-1.console.aws.amazon.com/iam/home?region=us-east-1#/authorization-details/{id} for complete details, " +
            $"or call the GetRequestAuthorizationDetails API with the following authorization id: {id}");
    }

    public static AwsServiceException AccessDenied(string message) =>
        new(message) { ErrorCode = "AccessDenied", StatusCode = HttpStatusCode.Forbidden };
}
