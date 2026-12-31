using System.Net;

#pragma warning disable CA1032 // Implement standard exception constructors - internal type
namespace InMemoryAws.Http;

/// <summary>What is wrong with the credentials a request was signed with.</summary>
internal enum AwsCredentialsFault
{
    /// <summary>A long-term key that is deleted or inactive, or credentials whose user or role is gone.</summary>
    UnknownKey,

    /// <summary>Temporary credentials with another session's token, or none.</summary>
    InvalidToken,

    /// <summary>Temporary credentials that have expired.</summary>
    Expired,

    SignatureMismatch,
}

/// <summary>
/// The refusal of a request signed with a key the cloud issued that is wrong or no longer works, as IAM, STS, SQS
/// and SNS answer it. DynamoDB and EventBridge use other codes (<see cref="ForJson"/>), as does S3
/// (<see cref="S3.S3RequestAuthentication"/>).
/// </summary>
internal sealed class AwsCredentialsException : AwsServiceException
{
    public AwsCredentialsException(AwsCredentialsFault fault)
        : base(MessageOf(fault))
    {
        Fault = fault;
        StatusCode = HttpStatusCode.Forbidden;
        ErrorCode = fault switch
        {
            AwsCredentialsFault.Expired => "ExpiredToken",
            AwsCredentialsFault.SignatureMismatch => "SignatureDoesNotMatch",
            _ => "InvalidClientTokenId",
        };
    }

    public AwsCredentialsFault Fault { get; }

    /// <summary>The same refusal as DynamoDB and EventBridge answer it.</summary>
    public AwsServiceException ForJson() => new(Fault == AwsCredentialsFault.InvalidToken ? MessageOf(AwsCredentialsFault.UnknownKey) : Message)
    {
        ErrorCode = Fault switch
        {
            AwsCredentialsFault.Expired => "ExpiredTokenException",
            AwsCredentialsFault.SignatureMismatch => "InvalidSignatureException",
            _ => "UnrecognizedClientException",
        },
    };

    private static string MessageOf(AwsCredentialsFault fault) => fault switch
    {
        AwsCredentialsFault.Expired => "The security token included in the request is expired",
        AwsCredentialsFault.SignatureMismatch =>
            "The request signature we calculated does not match the signature you provided. Check your AWS Secret Access Key and signing method. Consult the service documentation for details.",
        // AWS ends it with a period for a key that isn't there, and without one for a token that is wrong.
        AwsCredentialsFault.InvalidToken => "The security token included in the request is invalid",
        _ => "The security token included in the request is invalid.",
    };
}
