// Translated from behavioral/s3/check_reblocking_sse_c_keeps_existing_ssec_objects_readable.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.reblocking-sse-c-keeps-existing-ssec-objects-readable</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReblockingSseCKeepsExistingSsecObjectsReadable
{
    private const string Check = "reblocking-sse-c-keeps-existing-ssec-objects-readable";

    private static readonly byte[] CustomerKey = SHA256.HashData("reblock scenario customer key"u8);
    private static readonly byte[] HeldBody = Encoding.UTF8.GetBytes("written while SSE-C uploads were allowed\n");
    private static readonly byte[] FreshBody = Encoding.UTF8.GetBytes("written after SSE-C was blocked again\n");

    /// <summary>
    /// Each default-encryption rule reads back member by member, and blocking SSE-C again refuses
    /// new SSE-C uploads while an SSE-C object stored before the block stays readable with its key.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/blocking-unblocking-s3-c-encryption-gpb.html
    /// </summary>
    [Test]
    [DisplayName("s3.reblocking-sse-c-keeps-existing-ssec-objects-readable")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-reblock-");
        var keyMd5 = Convert.ToBase64String(MD5.HashData(CustomerKey));

        await s3.PutBucketEncryptionAsync(Rule(bucket, "AES256", false, "NONE"));
        await RuleUntil(s3, bucket, RuleDict("AES256", false, "NONE"));

        // The unblock is a bucket setting; the first SSE-C upload waits for it to take effect.
        PutObjectResponse? held = null;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var error = await FidelityContext.CaptureError(async () => held = await PutSsec(s3, bucket, "held.bin", HeldBody));
            if (error is null)
            {
                break;
            }

            if (error.Code != "AccessDenied")
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(1 << attempt, 8)));
        }

        Ensure(held is not null, "an SSE-C upload was still refused after SSE-C was unblocked");
        Ensure(held.ServerSideEncryptionCustomerProvidedKeyMD5 == keyMd5, $"PutObject echoed SSECustomerKeyMD5 {Py.Repr(held.ServerSideEncryptionCustomerProvidedKeyMD5)}, expected {Py.Repr(keyMd5)}");

        await s3.PutBucketEncryptionAsync(Rule(bucket, "aws:kms", true, "SSE-C"));
        var closed = await RuleUntil(s3, bucket, RuleDict("aws:kms", true, "SSE-C"));
        Ensure(
            ((Dictionary<string, object?>)closed["ApplyServerSideEncryptionByDefault"]!).ContainsKey("KMSMasterKeyID") == false,
            $"a rule set without a key id read back with one: {Py.Repr(closed)}");

        var caller = ctx.CallerArn;
        (string?, string?) expected = ("AccessDenied",
            $"User: {caller} is not authorized to perform: s3:PutObject on resource: "
            + $"\"arn:aws:s3:::{bucket}/late.bin\" because this bucket has blocked upload requests that "
            + "specify Server Side Encryption with Customer provided keys (SSE-C). Please specify a "
            + "different server-side encryption type.");

        // The re-block also takes effect asynchronously: poll until the upload is refused.
        (string?, string?)? got = null;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var error = await FidelityContext.CaptureError(async () =>
            {
                await PutSsec(s3, bucket, "late.bin", Encoding.UTF8.GetBytes("must not be stored\n"));
                await s3.DeleteObjectAsync(bucket, "late.bin");
            });
            if (error is not null)
            {
                got = (error.Code, error.Message ?? string.Empty);
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(1 << attempt, 8)));
        }

        Ensure(
            got == expected,
            $"a new SSE-C upload after the re-block answered {(got is { } g ? S3Fidelity.Repr(g) : "None")}, not {S3Fidelity.Repr(expected)}");
        var late = await S3Fidelity.ClientError(() => s3.GetObjectMetadataAsync(bucket, "late.bin"), "expected a refusal, but the call succeeded");
        Ensure(late.Code == "404", "the refused SSE-C upload left an object at late.bin");

        using (var read = await s3.GetObjectAsync(new GetObjectRequest
        {
            BucketName = bucket,
            Key = "held.bin",
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = Convert.ToBase64String(CustomerKey),
        }))
        {
            var body = await S3Fidelity.ReadBody(read);
            Ensure(body.AsSpan().SequenceEqual(HeldBody), $"the pre-existing SSE-C object read back {Py.Repr(body)}");
            var reported = (read.ServerSideEncryptionCustomerMethod?.Value, read.ServerSideEncryptionCustomerProvidedKeyMD5);
            Ensure(
                reported == ("AES256", keyMd5),
                $"GetObject reported SSE-C as ({Py.Repr(reported.Item1)}, {Py.Repr(reported.Item2)})");
        }

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "fresh.txt", InputStream = new MemoryStream(FreshBody) });
        var head = await s3.GetObjectMetadataAsync(bucket, "fresh.txt");
        var fresh = (head.ServerSideEncryptionMethod?.Value, head.BucketKeyEnabled);
        Ensure(
            fresh == ("aws:kms", true),
            "an upload with no encryption headers must take the new aws:kms default with a bucket key; "
            + $"got ({Py.Repr(fresh.Item1)}, {Py.Repr(fresh.Item2)})");

        var keys = (await S3CoreFidelity.ListAllKeys(s3, bucket)).Order(StringComparer.Ordinal).ToList();
        Ensure(keys.SequenceEqual(["fresh.txt", "held.bin"]), $"the bucket lists {Py.Repr(keys)}");
    }

    /// <summary><c>_OPEN_RULE</c> / <c>_CLOSED_RULE</c> as the request that sets it.</summary>
    private static PutBucketEncryptionRequest Rule(string bucket, string algorithm, bool bucketKey, string blocked) => new()
    {
        BucketName = bucket,
        ServerSideEncryptionConfiguration = new ServerSideEncryptionConfiguration
        {
            ServerSideEncryptionRules =
            [
                new ServerSideEncryptionRule
                {
                    ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault { ServerSideEncryptionAlgorithm = new ServerSideEncryptionMethod(algorithm) },
                    BucketKeyEnabled = bucketKey,
                    BlockedEncryptionTypes = new BlockedEncryptionTypes { EncryptionType = [blocked] },
                },
            ],
        },
    };

    /// <summary>The rule as boto3 hands it back.</summary>
    private static Dictionary<string, object?> RuleDict(string algorithm, bool bucketKey, string blocked) => new(StringComparer.Ordinal)
    {
        ["ApplyServerSideEncryptionByDefault"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["SSEAlgorithm"] = algorithm },
        ["BucketKeyEnabled"] = bucketKey,
        ["BlockedEncryptionTypes"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["EncryptionType"] = new List<object?> { blocked } },
    };

    /// <summary>A rule GetBucketEncryption answered, with only the members it carries, as boto3 hands it back.</summary>
    private static Dictionary<string, object?> Boto(ServerSideEncryptionRule rule)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (rule.ServerSideEncryptionByDefault is { } byDefault)
        {
            var apply = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (byDefault.ServerSideEncryptionAlgorithm is { } algorithm)
            {
                apply["SSEAlgorithm"] = algorithm.Value;
            }

            if (byDefault.ServerSideEncryptionKeyManagementServiceKeyId is { } keyId)
            {
                apply["KMSMasterKeyID"] = keyId;
            }

            result["ApplyServerSideEncryptionByDefault"] = apply;
        }

        if (rule.BucketKeyEnabled is { } bucketKey)
        {
            result["BucketKeyEnabled"] = bucketKey;
        }

        if (rule.BlockedEncryptionTypes is { } blocked)
        {
            result["BlockedEncryptionTypes"] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["EncryptionType"] = (blocked.EncryptionType ?? []).Select(t => (object?)(string)t).ToList(),
            };
        }

        return result;
    }

    /// <summary><c>_rule_until(s3, bucket, want)</c>: polls GetBucketEncryption until its single rule equals <paramref name="want"/>.</summary>
    private static async Task<Dictionary<string, object?>> RuleUntil(IAmazonS3 s3, string bucket, Dictionary<string, object?> want)
    {
        List<Dictionary<string, object?>>? last = null;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var rules = (await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket }))
                .ServerSideEncryptionConfiguration.ServerSideEncryptionRules.Select(Boto).ToList();
            last = rules;
            if (Py.Equal(rules, new List<object?> { want }))
            {
                return rules[0];
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(1 << attempt, 8)));
        }

        throw Fail($"GetBucketEncryption never returned [{Py.Repr(want)}]; last read {Py.Repr(last)}");
    }

    private static Task<PutObjectResponse> PutSsec(IAmazonS3 s3, string bucket, string key, byte[] body) =>
        s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(body),
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = Convert.ToBase64String(CustomerKey),
        });
}
