// Translated from behavioral/s3/check_s3_objver_get_with_a_malformed_version_id_rejected_invalid_argument.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-get-with-a-malformed-version-id-rejected-invalid-argument</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverGetWithAMalformedVersionIdRejectedInvalidArgument
{
    /// <summary>
    /// A version id S3 never minted — a real id with its tail rewritten, or a plain word — is
    /// InvalidArgument (400), not NoSuchVersion (404) or the current version.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-get-with-a-malformed-version-id-rejected-invalid-argument")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-badv-");
        var puts = await SeedEstate(ctx, bucket);
        var real = puts.Prod.VersionId;
        var forged = real[..^4] + (!real.EndsWith("AAAA", StringComparison.Ordinal) ? "AAAA" : "BBBB");

        foreach (var bad in new[] { forged, "not-a-version" })
        {
            var (code, status, message) = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, ProdKey, r => r.VersionId = bad));
            Ensure(
                (code, status) == ("InvalidArgument", 400),
                $"a version id S3 never issued ({Py.Repr(bad)}) must be refused InvalidArgument/400; got {Py.Repr((code, status))}");
            Ensure(
                message == "Invalid version id specified",
                $"an InvalidArgument for a malformed version id must carry S3's own wording; got {Py.Repr(message)}");
            // botocore keeps the error document's ArgumentName and ArgumentValue; the .NET SDK doesn't,
            // so the request is sent again over raw HTTP.
            var raw = await S3Fidelity.RawObject(ctx, HttpMethod.Get, bucket, ProdKey, $"versionId={Uri.EscapeDataString(bad)}");
            var arg = (raw.Member("ArgumentName"), raw.Member("ArgumentValue"));
            Ensure(
                arg == ("versionId", bad),
                $"the error must name the rejected argument and echo the value sent, ('versionId', {Py.Repr(bad)}); got {Py.Repr(arg)}");
        }

        var body = await S3Fidelity.ReadBody(await S3Fidelity.GetObject(s3, bucket, ProdKey, r => r.VersionId = real));
        Ensure(body.AsSpan().SequenceEqual(ProdBody), $"positive control: the real id still reads its bytes; got {Py.Repr(body)}");
    }
}
