// Translated from behavioral/s3/check_put_bucket_cors_unlisted_checksum_algorithm_hint_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-bucket-cors-unlisted-checksum-algorithm-hint-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutBucketCorsUnlistedChecksumAlgorithmHintRejected
{
    private const string AlgorithmHeader = "x-amz-sdk-checksum-algorithm";

    /// <summary>
    /// A PutBucketCors whose checksum algorithm header names no supported algorithm is refused even
    /// beside a valid CRC32 checksum, and stores nothing; the same request naming CRC32 is stored.
    /// </summary>
    [Test]
    [DisplayName("s3.put-bucket-cors-unlisted-checksum-algorithm-hint-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // _write: before-sign.s3.PutBucketCors rewrites the algorithm header to `hint` after CRC32 is
        // computed; what goes out is noted as (hint, crc32 present).
        string? hint = null;
        List<(string? Hint, bool Crc)> sent = [];
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            if (hint is not null && request.OriginalRequest is PutCORSConfigurationRequest)
            {
                S3Fidelity.SetRequestHeader(request, AlgorithmHeader, hint);
                sent.Add((S3Fidelity.RequestHeader(request, AlgorithmHeader), S3Fidelity.RequestHeader(request, "x-amz-checksum-crc32") is { Length: > 0 }));
            }
        });
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-s3cka-", client: s3);

        async Task Write(string algorithm, CORSRule rule)
        {
            hint = algorithm;
            try
            {
                await s3.PutCORSConfigurationAsync(new PutCORSConfigurationRequest
                {
                    BucketName = bucket,
                    Configuration = new CORSConfiguration { Rules = [rule] },
                    ChecksumAlgorithm = ChecksumAlgorithm.CRC32,
                });
            }
            finally
            {
                hint = null;
            }
        }

        var absent = (404, "NoSuchCORSConfiguration", "The CORS configuration does not exist");
        var got = await Refusal(() => s3.GetCORSConfigurationAsync(new GetCORSConfigurationRequest { BucketName = bucket }));
        Ensure(got == absent, $"a new bucket's CORS read answered {got}");

        var rule = new CORSRule { AllowedOrigins = ["https://example.com"], AllowedMethods = ["GET"], MaxAgeSeconds = 300 };
        got = await Refusal(() => Write("CRC16", rule));
        Ensure(sent.SequenceEqual([("CRC16", true)]), $"the request went out as (hint, crc32 present) {Show(sent)}");
        Ensure(got == (400, "InvalidRequest", "Value for x-amz-sdk-checksum-algorithm header is invalid."),
            $"the unlisted checksum algorithm answered {got}");
        got = await Refusal(() => s3.GetCORSConfigurationAsync(new GetCORSConfigurationRequest { BucketName = bucket }));
        Ensure(got == absent, $"after the refused write the CORS read answered {got}");

        sent.Clear();
        await Write("CRC32", rule);
        Ensure(sent.SequenceEqual([("CRC32", true)]), $"the request went out as (hint, crc32 present) {Show(sent)}");
        var stored = (await s3.GetCORSConfigurationAsync(new GetCORSConfigurationRequest { BucketName = bucket })).Configuration.Rules;
        Ensure(stored.Count == 1
            && stored[0].AllowedOrigins.SequenceEqual(rule.AllowedOrigins)
            && stored[0].AllowedMethods.SequenceEqual(rule.AllowedMethods)
            && stored[0].MaxAgeSeconds == rule.MaxAgeSeconds,
            $"after the CRC32 write the bucket holds {string.Join(", ", stored.Select(r => $"{{AllowedOrigins={Py.Repr(r.AllowedOrigins)}, AllowedMethods={Py.Repr(r.AllowedMethods)}, MaxAgeSeconds={r.MaxAgeSeconds}}}"))}");
    }

    private static string Show(List<(string? Hint, bool Crc)> sent) =>
        "[" + string.Join(", ", sent.Select(s => $"({Py.Repr(s.Hint)}, {(s.Crc ? "True" : "False")})")) + "]";

    /// <summary>(status, code, message) of the error fn raises; a success raises, quoting the response.</summary>
    private static async Task<(int, string?, string?)> Refusal(Func<Task> fn)
    {
        var error = await S3Fidelity.Error(fn, "the call was expected to be refused but answered");
        return ((int)error.StatusCode, error.Code, error.Message);
    }
}
