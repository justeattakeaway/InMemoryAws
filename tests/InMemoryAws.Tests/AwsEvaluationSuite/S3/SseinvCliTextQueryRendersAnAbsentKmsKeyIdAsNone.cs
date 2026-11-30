// Translated from behavioral/s3/check_sseinv_cli_text_query_renders_an_absent_kms_key_id_as_none.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.sseinv-cli-text-query-renders-an-absent-kms-key-id-as-none</summary>
[Category("AwsEvaluationSuite")]
public sealed class SseinvCliTextQueryRendersAnAbsentKmsKeyIdAsNone
{
    /// <summary>
    /// CLI <c>get-bucket-encryption --output text</c> prints <c>None</c> for an absent KMS key id
    /// (aws:kms without a key, SSE-S3) and the key id when set, each line matching the SDK's view.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_GetBucketEncryption.html
    /// </summary>
    /// <remarks>
    /// The AWS CLI is not run here (as in the other CLI ports): the command is the request it sends,
    /// made through the SDK, and its output is rendered as the CLI renders the query
    /// <c>ServerSideEncryptionConfiguration.Rules[0].ApplyServerSideEncryptionByDefault.[SSEAlgorithm,KMSMasterKeyID]</c>
    /// as text (a tab-separated row, a missing value printed <c>None</c>). The check creates a KMS key
    /// only to name its ARN; the cloud models no KMS, so a stand-in ARN names it.
    /// </remarks>
    [Test]
    [DisplayName("s3.sseinv-cli-text-query-renders-an-absent-kms-key-id-as-none")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var tok = FidelityContext.UniqueName("sim2real-sseinv-cli-");
        var keyArn = S3Fidelity.KmsKeyArn(ctx);
        var plan = new (string Bucket, string? Algorithm, string? KeyId, string Want)[]
        {
            ($"{tok}-awskms", "aws:kms", null, "aws:kms\tNone"),
            ($"{tok}-key", "aws:kms", keyArn, $"aws:kms\t{keyArn}"),
            ($"{tok}-aes", null, null, "AES256\tNone"),
        };
        foreach (var (bucket, algorithm, keyId, _) in plan)
        {
            await S3SseInv.Bucket(ctx, bucket);
            if (algorithm is not null)
            {
                await S3SseInv.SetDefault(s3, bucket, algorithm, keyId);
            }
        }

        foreach (var (bucket, _, _, want) in plan)
        {
            // aws s3api get-bucket-encryption --bucket <bucket> --query <_QUERY> --output text
            var rules = (await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket })).ServerSideEncryptionConfiguration?.ServerSideEncryptionRules ?? [];
            var byDefault = rules.FirstOrDefault()?.ServerSideEncryptionByDefault;
            var stdout = $"{byDefault?.ServerSideEncryptionAlgorithm?.Value ?? "None"}\t{byDefault?.ServerSideEncryptionKeyManagementServiceKeyId ?? "None"}\n";
            Ensure(stdout.Trim('\n') == want, $"{bucket}: the CLI printed {Py.Repr(stdout)}, want {Py.Repr(want)}");

            var sdk = (Dictionary<string, object?>)(await S3SseInv.DefaultRule(s3, bucket))["ApplyServerSideEncryptionByDefault"]!;
            var sdkLine = $"{sdk["SSEAlgorithm"]}\t{sdk.GetValueOrDefault("KMSMasterKeyID", "None")}";
            Ensure(sdkLine == want, $"{bucket}: the SDK view {Py.Repr(sdk)} disagrees with the CLI");
        }
    }
}
