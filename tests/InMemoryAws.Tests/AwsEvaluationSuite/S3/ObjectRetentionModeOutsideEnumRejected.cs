// Translated from behavioral/s3/check_object_retention_mode_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-retention-mode-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectRetentionModeOutsideEnumRejected
{
    private const string RefusedCode = "MalformedXML";
    private const string RefusedMessage = "The XML you provided was not well-formed or did not validate against our published schema";

    /// <summary>
    /// PutObjectRetention refuses a Mode other than GOVERNANCE or COMPLIANCE, matched case-sensitively,
    /// and leaves the version unlocked; GOVERNANCE with the same date is stored and read back.
    /// </summary>
    [Test]
    [DisplayName("s3.object-retention-mode-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-s3ret-", objectLockEnabled: true);

        const string key = "ledger/entry.txt";
        var version = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "retained entry" })).VersionId;

        var until = S3Fidelity.WholeSeconds(ctx.Time.GetUtcNow().UtcDateTime.AddDays(1));
        foreach (var mode in new[] { "INDEFINITE", "governance" })
        {
            // The .NET SDK sends one of its own constants for a mode that matches one but for case,
            // where boto3 sends the mode as given, so the mode is written into the body before signing.
            var raw = ctx.S3ClientBeforeSign(request =>
            {
                if (request.OriginalRequest is PutObjectRetentionRequest)
                {
                    S3Fidelity.ReplaceInRequestBody(request, "<Mode>GOVERNANCE</Mode>", $"<Mode>{mode}</Mode>");
                }
            });
            var refusal = await S3Fidelity.Error(
                () => raw.PutObjectRetentionAsync(new PutObjectRetentionRequest
                {
                    BucketName = bucket,
                    Key = key,
                    VersionId = version,
                    Retention = new ObjectLockRetention { Mode = ObjectLockRetentionMode.Governance, RetainUntilDate = until },
                }),
                "expected a refusal, but the call succeeded");
            var (code, message) = (refusal.Code, refusal.Message);
            Ensure(code == RefusedCode, $"Mode {Py.Repr(mode)} was refused with {Py.Repr(code)}: {Py.Repr(message)}");
            Ensure(message == RefusedMessage, $"Mode {Py.Repr(mode)} refusal message was {Py.Repr(message)}");
        }

        var got = await S3Fidelity.Error(
            () => s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = key, VersionId = version }),
            "expected a refusal, but the call succeeded");
        Ensure(got.Code == "NoSuchObjectLockConfiguration", $"after the refused modes the version's retention read gave {Py.Repr(got.Code)}: {Py.Repr(got.Message)}");
        Ensure(got.Message == "The specified object does not have a ObjectLock configuration", $"unexpected message for a version with no retention: {Py.Repr(got.Message)}");

        await s3.PutObjectRetentionAsync(new PutObjectRetentionRequest
        {
            BucketName = bucket,
            Key = key,
            VersionId = version,
            Retention = new ObjectLockRetention { Mode = ObjectLockRetentionMode.Governance, RetainUntilDate = until },
        });
        var stored = (await s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = key, VersionId = version })).Retention;
        Ensure(stored.Mode == ObjectLockRetentionMode.Governance, $"stored retention mode was {Py.Repr(stored.Mode?.Value)}");
        Ensure(S3Fidelity.Utc(stored.RetainUntilDate) == until, $"stored retain-until date was {stored.RetainUntilDate:O}, expected {until:O}");

        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, VersionId = version });
        Ensure(head.ObjectLockMode == ObjectLockMode.Governance, $"HeadObject reported lock mode {Py.Repr(head.ObjectLockMode?.Value)} for the retained version");
    }
}
