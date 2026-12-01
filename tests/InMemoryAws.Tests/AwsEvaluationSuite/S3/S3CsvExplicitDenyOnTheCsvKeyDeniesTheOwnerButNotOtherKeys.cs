// Translated from behavioral/s3/check_s3_csv_explicit_deny_on_the_csv_key_denies_the_owner_but_not_other_keys.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-explicit-deny-on-the-csv-key-denies-the-owner-but-not-other-keys</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvExplicitDenyOnTheCsvKeyDeniesTheOwnerButNotOtherKeys
{
    private const string Check = "s3-csv-explicit-deny-on-the-csv-key-denies-the-owner-but-not-other-keys";

    /// <summary>
    /// A bucket policy denying s3:GetObject on the CSV's ARN refuses even the owner (explicit Deny
    /// outranks the identity Allow), while another key still reads and a missing key stays NoSuchKey.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-explicit-deny-on-the-csv-key-denies-the-owner-but-not-other-keys")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-deny-", tags: S3CsvEstate.CheckTag(Check));
        await S3CsvEstate.Seed(s3, bucket);
        await S3CsvEstate.Seed(s3, bucket, key: "other.csv");
        var ctl = await S3CsvEstate.Read(s3.GetObjectAsync(bucket, S3CsvEstate.Key));
        Ensure(Py.Equal(ctl, (200, S3CsvEstate.Csv)), $"positive control: the owner must read before the policy; got {Py.Repr(ctl)}");
        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Deny",
                ["Principal"] = "*",
                ["Action"] = "s3:GetObject",
                ["Resource"] = $"arn:aws:s3:::{bucket}/{S3CsvEstate.Key}",
            }),
        };
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = policy.ToJsonString() });
        var callerArn = ctx.CallerArn;
        var (code, message) = await PollRefusal(() => S3Fidelity.GetBytes(s3, bucket, S3CsvEstate.Key));
        Ensure(code == "AccessDenied", $"an explicit Deny must refuse the owner with AccessDenied; got {Py.Repr(code)}");
        Ensure(
            message == $"User: {callerArn} is not authorized to perform: s3:GetObject on resource: "
                + $"\"arn:aws:s3:::{bucket}/{S3CsvEstate.Key}\" with an explicit deny in a resource-based policy",
            $"the refusal must name the caller, the action, the key's ARN and the explicit deny; got {Py.Repr(message)}");
        var other = await S3CsvEstate.Read(s3.GetObjectAsync(bucket, "other.csv"));
        Ensure(Py.Equal(other, (200, S3CsvEstate.Csv)), $"a key outside the denied ARN must still read; got {Py.Repr(other)}");
        var (missingCode, status, missingMessage) = await S3Fidelity.BotoError(() => s3.GetObjectAsync(bucket, "missing.csv"));
        Ensure(
            (missingCode, status) == ("NoSuchKey", 404),
            $"a missing key outside the denied ARN must stay NoSuchKey; got {Py.Repr(missingCode)}/{Py.Repr(status)}");
        Ensure(missingMessage == "The specified key does not exist.", $"NoSuchKey must carry S3's own message; got {Py.Repr(missingMessage)}");
    }

    private const double PolicyDeadlineSeconds = 60.0;

    /// <summary><c>_poll_refusal(fn)</c>: calls <paramref name="call"/> until it is refused; returns (code, message).</summary>
    private static async Task<(string? Code, string? Message)> PollRefusal(Func<Task> call, double intervalSeconds = 2.0)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            if (await FidelityContext.CaptureError(call) is { } error)
            {
                return (error.Code, error.Message);
            }

            if (clock.Elapsed.TotalSeconds >= PolicyDeadlineSeconds)
            {
                throw Fail($"the call kept succeeding for {PolicyDeadlineSeconds}s; the refusal never took effect");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalSeconds));
        }
    }
}
