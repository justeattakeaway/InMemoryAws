// Translated from behavioral/s3/check_put_bucket_policy_unlisted_checksum_algorithm_hint_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-bucket-policy-unlisted-checksum-algorithm-hint-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutBucketPolicyUnlistedChecksumAlgorithmHintRejected
{
    private const string Hint = "x-amz-sdk-checksum-algorithm";

    /// <summary>
    /// PutBucketPolicy naming an unsupported checksum algorithm is refused beside a valid CRC32
    /// checksum and leaves the bucket without a policy; naming CRC32, the same policy is stored.
    /// </summary>
    [Test]
    [DisplayName("s3.put-bucket-policy-unlisted-checksum-algorithm-hint-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // _put_policy: before-sign.s3.PutBucketPolicy sets the algorithm header to `algorithm`;
        // what goes out is noted as (hint, crc32 sent).
        string? algorithm = null;
        List<(string? Hint, bool Crc)> wire = [];
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            if (algorithm is not null && request.OriginalRequest is PutBucketPolicyRequest)
            {
                S3Fidelity.SetRequestHeader(request, Hint, algorithm);
                wire.Add((S3Fidelity.RequestHeader(request, Hint), S3Fidelity.RequestHeader(request, "x-amz-checksum-crc32") is not null));
            }
        });
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-s3pka-", client: s3);

        async Task PutPolicy(string document, string hint)
        {
            algorithm = hint;
            try
            {
                await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = document, ChecksumAlgorithm = ChecksumAlgorithm.CRC32 });
            }
            finally
            {
                algorithm = null;
            }
        }

        var statement = new JsonObject
        {
            ["Sid"] = "OwnAccountReadsObjects",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
            ["Action"] = "s3:GetObject",
            ["Resource"] = $"arn:aws:s3:::{bucket}/*",
        };
        var document = new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray(statement.DeepClone()) }.ToJsonString();
        var noPolicy = (404, "NoSuchBucketPolicy", "The bucket policy does not exist");

        // The .NET SDK answers NoSuchBucketPolicy as an empty success, so the read goes out raw.
        var got = await PolicyError(ctx, bucket);
        Ensure(got == noPolicy, $"a new bucket's policy read answered {got}");

        got = await ErrorOf(() => PutPolicy(document, "SHA3"));
        Ensure(wire.SequenceEqual([("SHA3", true)]), $"the policy write went out as (hint, crc32 sent) {Show(wire)}");
        Ensure(got == (400, "InvalidRequest", "Value for x-amz-sdk-checksum-algorithm header is invalid."),
            $"an unsupported checksum algorithm on PutBucketPolicy answered {got}");
        got = await PolicyError(ctx, bucket);
        Ensure(got == noPolicy, $"the policy read after the refusal answered {got}");

        wire.Clear();
        await PutPolicy(document, "CRC32");
        Ensure(wire.SequenceEqual([("CRC32", true)]), $"the policy write went out as (hint, crc32 sent) {Show(wire)}");
        var stored = JsonNode.Parse((await s3.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket })).Policy)!["Statement"];
        Ensure(JsonNode.DeepEquals(stored, new JsonArray(statement.DeepClone())),
            $"after the CRC32 write the bucket policy holds {stored?.ToJsonString()}");
    }

    private static string Show(List<(string? Hint, bool Crc)> sent) =>
        "[" + string.Join(", ", sent.Select(s => $"({Py.Repr(s.Hint)}, {(s.Crc ? "True" : "False")})")) + "]";

    private static async Task<(int, string?, string?)> PolicyError(FidelityContext ctx, string bucket)
    {
        var error = await S3Fidelity.RawError(ctx, "GET", $"{bucket}?policy", "a refusal was expected; the policy read answered");
        return ((int)error.StatusCode, error.Code, error.Message);
    }

    /// <summary>HTTP status, code and message fn is refused with; an accepted call raises.</summary>
    private static async Task<(int, string?, string?)> ErrorOf(Func<Task> fn)
    {
        var error = await S3Fidelity.Error(fn, "a refusal was expected; the call answered");
        return ((int)error.StatusCode, error.Code, error.Message);
    }
}
