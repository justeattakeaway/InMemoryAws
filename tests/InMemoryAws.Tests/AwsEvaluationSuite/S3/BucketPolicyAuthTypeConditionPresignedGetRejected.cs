// Translated from behavioral/s3/check_bucket_policy_auth_type_condition_presigned_get_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-policy-auth-type-condition-presigned-get-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketPolicyAuthTypeConditionPresignedGetRejected
{
    private const string Check = "bucket-policy-auth-type-condition-presigned-get-rejected";
    private static readonly byte[] Body = "query-string-signed-read"u8.ToArray();

    private static string Repr((int Status, byte[] Body) answer) => $"({answer.Status}, {Py.Repr(answer.Body)})";

    /// <summary>
    /// A Deny on s3:GetObject keyed on s3:authType REST-QUERY-STRING refuses a presigned GET with a
    /// 403 AccessDenied document, while the same object read with a header-signed request is served.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/developerguide/sig-v4-authenticating-requests.html
    /// https://docs.aws.amazon.com/service-authorization/latest/reference/list_s3.html
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-policy-auth-type-condition-presigned-get-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-authtype-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3BucketCompare.Put(s3, bucket, "report.txt", Body);

        async Task<(int Status, byte[] Body)> PresignedGet()
        {
            var url = S3Fidelity.Presign(ctx, "GET", bucket, "report.txt", 300);
            var (answered, _, bytes) = await S3Fidelity.Http(ctx, "GET", url);
            return (answered, bytes);
        }

        static bool Served((int Status, byte[] Body) answer) => answer.Status == 200 && answer.Body.AsSpan().SequenceEqual(Body);

        var before = await PresignedGet();
        Ensure(Served(before), $"with no policy a presigned GET must serve the object, got {Repr(before)}");

        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest
        {
            BucketName = bucket,
            Policy = S3PolicyConditionProbes.DenyPolicy(
                ctx,
                "NoQueryStringSignedReads",
                "s3:GetObject",
                $"{bucket}/*",
                new JsonObject { ["StringEquals"] = new JsonObject { ["s3:authType"] = "REST-QUERY-STRING" } }),
        });
        ctx.OnCleanup(() => s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket }));

        var (status, body) = await S3PolicyConditionProbes.Until(ctx, PresignedGet, r => r.Status != 200, "the auth-type Deny takes effect", streak: 3);
        Ensure(status == 403, $"a presigned GET under the Deny answered HTTP {status}, expected 403");
        var want = ("AccessDenied", S3PolicyConditionProbes.DenialMessage(ctx, "s3:GetObject", $"{bucket}/report.txt"));
        var got = S3Fidelity.XmlCodeMessage(body);
        Ensure(got == want, $"the presigned GET's error document: expected {S3Fidelity.Repr(want)}, got {S3Fidelity.Repr(got)}");

        var signed = await S3Fidelity.GetBytes(s3, bucket, "report.txt");
        Ensure(
            signed.AsSpan().SequenceEqual(Body),
            $"a header-signed GetObject is REST-HEADER, outside the condition, and must be served; read {Py.Repr(signed)}");

        await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
        var after = await S3PolicyConditionProbes.Until(ctx, PresignedGet, r => r.Status == 200, "the presigned GET after the policy is removed");
        Ensure(Served(after), $"with the policy removed a presigned GET must serve the object, got {Repr(after)}");
    }
}
