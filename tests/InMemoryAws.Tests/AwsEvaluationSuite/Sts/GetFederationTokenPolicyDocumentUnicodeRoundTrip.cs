// Translated from behavioral/sts/check_get_federation_token_policy_document_unicode_round_trip.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using S3Tag = Amazon.S3.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-federation-token-policy-document-unicode-round-trip</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetFederationTokenPolicyDocumentUnicodeRoundTrip
{
    private const string Check = "get-federation-token-policy-document-unicode-round-trip";

    /// <summary>
    /// A GetFederationToken session-policy Deny on an S3 object key with accented Latin and CJK characters
    /// blocks GetObject on that exact key and leaves a sibling ASCII key readable, so the unicode Resource
    /// ARN survives the policy round trip byte-exact.
    /// </summary>
    [Test]
    [DisplayName("sts.get-federation-token-policy-document-unicode-round-trip")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a federated session reads objects its session policy does not allow")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var s3 = ctx.S3;
        var region = ctx.Region;

        var bucketName = FidelityContext.UniqueName("sim2real-behav-fedpolkey-");
        await CreateBucket(s3, bucketName, region);
        ctx.OnCleanup(() => EmptyAndDeleteBucket(s3, bucketName));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest
        {
            BucketName = bucketName,
            TagSet = [new S3Tag { Key = "sim2real", Value = Check }],
        });

        var unicodeKey = "caf\u00e9/\u65e5\u672c\u8a9e/Z\u00fcrich-r\u00e9sum\u00e9.txt";
        var asciiKey = "plain/other.txt";
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucketName,
            Key = unicodeKey,
            InputStream = new MemoryStream("unicode-target"u8.ToArray()),
        });
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucketName,
            Key = asciiKey,
            InputStream = new MemoryStream("ascii-target"u8.ToArray()),
        });

        var userName = FidelityContext.UniqueName("sim2real-behav-fedpol-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new IamTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        JsonNode? basePolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("sts:GetFederationToken", "s3:GetObject"),
                ["Resource"] = "*",
            }),
        };
        var policyName = "sim2real-behav-fedpol-policy";
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = userName, PolicyName = policyName, PolicyDocument = Dumps(basePolicy) });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = policyName }));

        var accessKey = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = accessKey.AccessKeyId }));
        var userCreds = new BasicAWSCredentials(accessKey.AccessKeyId, accessKey.SecretAccessKey);
        var baseClient = StsClientWithCreds(ctx, userCreds);
        await WaitForNewCredentials(baseClient);

        // Sid values must be plain alphanumeric (MalformedPolicyDocument), so the unicode under test
        // lives in the Resource ARN's object-key segment.
        var unicodeResourceArn = $"arn:aws:s3:::{bucketName}/{unicodeKey}";
        JsonNode? denyPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject
                {
                    ["Sid"] = "AllowGetObject",
                    ["Effect"] = "Allow",
                    ["Action"] = "s3:GetObject",
                    ["Resource"] = $"arn:aws:s3:::{bucketName}/*",
                },
                new JsonObject
                {
                    ["Sid"] = "DenyExactUnicodeKey",
                    ["Effect"] = "Deny",
                    ["Action"] = "s3:GetObject",
                    ["Resource"] = unicodeResourceArn,
                }),
        };
        var federation = await baseClient.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = Py.Head(FidelityContext.UniqueName("fedpolkey-"), 32),
            Policy = Dumps(denyPolicy),
        });
        var scopedCreds = federation.Credentials;
        var federatedArn = federation.FederatedUser.Arn;
        var scopedS3 = S3ClientWithCreds(ctx, scopedCreds);

        var error = await ClientError(() => scopedS3.GetObjectAsync(new GetObjectRequest { BucketName = bucketName, Key = unicodeKey }));
        Ensure(
            error == ("AccessDenied", $"User: {federatedArn} is not authorized to perform: s3:GetObject on resource: \"{unicodeResourceArn}\" with an explicit deny in a session policy"),
            $"expected AccessDenied on GetObject({Py.Repr(unicodeKey)}) via the unicode-scoped Deny (independent scoped-credentials S3 client), got {Py.Repr(error)}");

        // The sibling key stays readable: the Deny did not degrade to a wildcard match.
        var body = await S3Fidelity.GetBytes(scopedS3, bucketName, asciiKey);
        Ensure(
            Py.Equal(body, "ascii-target"u8.ToArray()),
            $"expected sibling ASCII-keyed object {Py.Repr(asciiKey)} to remain readable and unaffected by the unicode-scoped Deny, got body {Py.Repr(body)}");
    }

    private static async Task CreateBucket(AmazonS3Client s3Client, string bucketName, string region)
    {
        if (region == "us-east-1")
        {
            await s3Client.PutBucketAsync(new PutBucketRequest { BucketName = bucketName });
        }
        else
        {
            await s3Client.PutBucketAsync(new PutBucketRequest { BucketName = bucketName, BucketRegionName = region });
        }
    }

    private static async Task EmptyAndDeleteBucket(AmazonS3Client s3Client, string bucketName)
    {
        await foreach (var page in s3Client.Paginators.ListVersions(new ListVersionsRequest { BucketName = bucketName }).Responses)
        {
            var objects = (page.Versions ?? []).Select(v => new KeyVersion { Key = v.Key, VersionId = v.VersionId }).ToList();

            if (objects.Count > 0)
            {
                // The SDK throws for the errors the response lists.
                await s3Client.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucketName, Objects = objects });
            }
        }

        await s3Client.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucketName });
    }

    private static AmazonS3Client S3ClientWithCreds(FidelityContext ctx, Credentials creds)
    {
        return ctx.S3Client(credentials: creds);
    }

    private static AmazonSecurityTokenServiceClient StsClientWithCreds(FidelityContext ctx, AWSCredentials creds)
    {
        return ctx.StsClient(credentials: creds);
    }

    private static async Task WaitForNewCredentials(AmazonSecurityTokenServiceClient stsClient, double timeoutS = 30.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? lastErr = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                await stsClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                return;
            }
            catch (AmazonServiceException err)
            {
                var code = err.ErrorCode;

                if (code is not ("InvalidClientTokenId" or "AccessDenied"))
                {
                    throw;
                }

                lastErr = err;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"new access key never became active within {timeoutS}s: {lastErr?.Message}");
    }

    /// <summary>
    /// Call fn() and return its botocore error (code, message); an unexpected success raises rather than
    /// surfacing as an error-code mismatch.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected this call to be denied, but it SUCCEEDED and returned {Py.Repr(result)}");
}
