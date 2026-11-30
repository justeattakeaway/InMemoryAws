// Translated from behavioral/s3/check_put_bucket_encryption_unknown_blocked_encryption_type_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-bucket-encryption-unknown-blocked-encryption-type-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutBucketEncryptionUnknownBlockedEncryptionTypeRejected
{
    private const string Check = "put-bucket-encryption-unknown-blocked-encryption-type-rejected";

    /// <summary>
    /// BlockedEncryptionTypes accepts only NONE and SSE-C: an unknown type is refused and leaves
    /// the stored rule and SSE-C writes as they were, while SSE-C itself blocks customer-key writes.
    /// </summary>
    [Test]
    [DisplayName("s3.put-bucket-encryption-unknown-blocked-encryption-type-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-blkenc-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket, alwaysLocate: true));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        var customerKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        await s3.PutBucketEncryptionAsync(SseS3Rule(bucket, "NONE"));
        var blocked = await Blocked(s3, bucket);
        Ensure(Py.Equal(blocked, new[] { "NONE" }), "the NONE rule was not stored");
        await s3.PutObjectAsync(SsecPut(bucket, "before.bin", "written before", customerKey));

        var got = await S3Fidelity.ErrorPair(() => s3.PutBucketEncryptionAsync(SseS3Rule(bucket, "SSE-KMS")), "the request was accepted instead of refused");
        Ensure(
            got == ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema"),
            $"an unknown BlockedEncryptionTypes value must be refused as MalformedXML; got {S3Fidelity.Repr(got)}");

        blocked = await Blocked(s3, bucket);
        Ensure(Py.Equal(blocked, new[] { "NONE" }), $"the refused update changed the stored rule to {Py.Repr(blocked)}");
        await s3.PutObjectAsync(SsecPut(bucket, "between.bin", "written between", customerKey));
        using (var between = await s3.GetObjectAsync(SsecGet(bucket, "between.bin", customerKey)))
        {
            var body = await S3Fidelity.ReadBody(between);
            Ensure(body.AsSpan().SequenceEqual("written between"u8), "the SSE-C object read back different bytes");
            Ensure(
                between.ServerSideEncryptionCustomerMethod?.Value == "AES256",
                $"the read did not report SSE-C: {Py.Repr(between.ServerSideEncryptionCustomerMethod?.Value)}");
        }

        await s3.PutBucketEncryptionAsync(SseS3Rule(bucket, "SSE-C"));
        blocked = await Blocked(s3, bucket);
        Ensure(Py.Equal(blocked, new[] { "SSE-C" }), $"the SSE-C block was stored as {Py.Repr(blocked)}");

        var denied = await S3Fidelity.ErrorPair(() => s3.PutObjectAsync(SsecPut(bucket, "after.bin", "must not land", customerKey)), "the request was accepted instead of refused");
        var caller = ctx.CallerArn;
        var expectedDenial =
            $"User: {caller} is not authorized to perform: s3:PutObject on resource: "
            + $"\"arn:aws:s3:::{bucket}/after.bin\" because this bucket has blocked upload requests "
            + "that specify Server Side Encryption with Customer provided keys (SSE-C). Please specify "
            + "a different server-side encryption type.";
        Ensure(
            denied == ("AccessDenied", expectedDenial),
            "a customer-key write to an SSE-C-blocked bucket must be AccessDenied naming the block; got "
            + $"{Py.Repr(denied.Code)} ({Py.Repr((denied.Message ?? "None").Replace(caller, "<caller>", StringComparison.Ordinal))})");
        var absent = await S3Fidelity.HeadErrorPair(() => s3.GetObjectMetadataAsync(bucket, "after.bin"), "the request was accepted instead of refused");
        Ensure(absent == ("404", "Not Found"), $"the blocked write left an object behind: {S3Fidelity.Repr(absent)}");

        var plain = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "plain.bin", ContentBody = "default encryption" });
        Ensure(
            plain.ServerSideEncryptionMethod?.Value == "AES256",
            $"a write without a customer key was not encrypted with SSE-S3: {Py.Repr(plain.ServerSideEncryptionMethod?.Value)}");
        using var earlierRead = await s3.GetObjectAsync(SsecGet(bucket, "before.bin", customerKey));
        var earlier = await S3Fidelity.ReadBody(earlierRead);
        Ensure(earlier.AsSpan().SequenceEqual("written before"u8), "an SSE-C object written before the block is no longer readable");
    }

    /// <summary><c>_sse_s3_rule(blocked)</c> as the request that sets it.</summary>
    private static PutBucketEncryptionRequest SseS3Rule(string bucket, params string[] blocked) => new()
    {
        BucketName = bucket,
        ServerSideEncryptionConfiguration = new ServerSideEncryptionConfiguration
        {
            ServerSideEncryptionRules =
            [
                new ServerSideEncryptionRule
                {
                    ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault { ServerSideEncryptionAlgorithm = ServerSideEncryptionMethod.AES256 },
                    BlockedEncryptionTypes = new BlockedEncryptionTypes { EncryptionType = [.. blocked] },
                },
            ],
        },
    };

    /// <summary><c>_blocked(s3, bucket)</c>: the one rule's <c>BlockedEncryptionTypes.EncryptionType</c>.</summary>
    private static async Task<List<string>?> Blocked(IAmazonS3 s3, string bucket)
    {
        var rules = (await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket })).ServerSideEncryptionConfiguration.ServerSideEncryptionRules;
        Ensure(rules.Count == 1, $"expected one default-encryption rule, got {rules.Count}");
        return rules[0].BlockedEncryptionTypes?.EncryptionType?.Select(t => (string)t).ToList();
    }

    private static PutObjectRequest SsecPut(string bucket, string key, string body, string customerKey) => new()
    {
        BucketName = bucket,
        Key = key,
        InputStream = new MemoryStream(Encoding.UTF8.GetBytes(body)),
        ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
        ServerSideEncryptionCustomerProvidedKey = customerKey,
    };

    private static GetObjectRequest SsecGet(string bucket, string key, string customerKey) => new()
    {
        BucketName = bucket,
        Key = key,
        ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
        ServerSideEncryptionCustomerProvidedKey = customerKey,
    };
}
