// Translated from behavioral/s3/check_s3_csv_get_of_a_missing_key_rejected_no_such_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-get-of-a-missing-key-rejected-no-such-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvGetOfAMissingKeyRejectedNoSuchKey
{
    private const string Check = "s3-csv-get-of-a-missing-key-rejected-no-such-key";

    /// <summary>
    /// GetObject on a key the bucket never held is 404 NoSuchKey; naming a VersionId real only
    /// for a DIFFERENT key turns that into 404 NoSuchVersion, so the version lookup — not whether
    /// the key itself ever existed — decides the error. HeadObject on the missing key is a bare 404.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-get-of-a-missing-key-rejected-no-such-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-nsk-", tags: [("sim2real-check", Check)]);
        await S3CsvEstate.Seed(s3, bucket);
        var foreignVid = (await S3CsvEstate.Seed(s3, bucket, key: "other.csv")).VersionId;
        var ctl = await S3CsvEstate.Read(s3.GetObjectAsync(bucket, S3CsvEstate.Key));
        Ensure(Py.Equal(ctl, (200, S3CsvEstate.Csv)), $"positive control: the seeded key must read; got {Py.Repr(ctl)}");

        var (code, status, message) = await S3Fidelity.BotoError(() => s3.GetObjectAsync(bucket, "missing.csv"));
        Ensure((code, status) == ("NoSuchKey", 404), $"a missing key must be 404 NoSuchKey; got {Py.Repr(code)}/{status}");
        Ensure(message == NoSuchKeyMessage, $"NoSuchKey must carry {Py.Repr(NoSuchKeyMessage)}; got {Py.Repr(message)}");

        (code, status, message) = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, "missing.csv", r => r.VersionId = foreignVid));
        Ensure(
            (code, status) == ("NoSuchVersion", 404),
            "a missing key read by a VersionId real for a different key must be 404 NoSuchVersion, "
            + $"not NoSuchKey; got {Py.Repr(code)}/{status}");
        Ensure(message == NoSuchVersionMessage, $"NoSuchVersion must carry {Py.Repr(NoSuchVersionMessage)}; got {Py.Repr(message)}");

        (code, status, message) = await S3Fidelity.BotoError(() => s3.GetObjectMetadataAsync(bucket, "missing.csv"));
        Ensure((code, status) == ("404", 404), $"HeadObject on a missing key must be a bare 404; got {Py.Repr(code)}/{status}");
        Ensure(message == Head404Message, $"a bodiless HeadObject 404 must carry {Py.Repr(Head404Message)}; got {Py.Repr(message)}");
    }

    private const string NoSuchKeyMessage = "The specified key does not exist.";
    private const string NoSuchVersionMessage = "The specified version does not exist.";
    private const string Head404Message = "Not Found";
}
