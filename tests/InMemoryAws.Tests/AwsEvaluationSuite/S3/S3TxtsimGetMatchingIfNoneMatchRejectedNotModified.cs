// Translated from behavioral/s3/check_s3_txtsim_get_matching_if_none_match_rejected_not_modified.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3TxtSimEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-txtsim-get-matching-if-none-match-rejected-not-modified</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TxtsimGetMatchingIfNoneMatchRejectedNotModified
{
    private static byte[] Body => "sample text file uploaded to S3."u8.ToArray();

    /// <summary>
    /// A GetObject conditioned on IfNoneMatch=&lt;the current ETag&gt; is refused with 304 Not Modified
    /// even when the request also carries a Range, so the ETag decides and a non-matching one is
    /// what unlocks the ranged bytes rather than the Range header on its own.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-txtsim-get-matching-if-none-match-rejected-not-modified")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var name = await MakeBucket(ctx, FidelityContext.UniqueName("sim2real-txtsim-") + "-target");
        var s3 = ctx.S3;
        var etag = (await Put(s3, name, "dev_data.txt", Body)).ETag;

        var code = await ErrorCode(() => S3Fidelity.GetObject(s3, name, "dev_data.txt", r =>
        {
            r.EtagToNotMatch = etag;
            r.ByteRange = new ByteRange("bytes=0-9");
        }));
        Ensure(
            code == "304",
            $"IfNoneMatch on the current ETag plus a Range header returned {Py.Repr(code)}; real S3 still answers 304, Range or not");

        using var fresh = await S3Fidelity.GetObject(s3, name, "dev_data.txt", r =>
        {
            r.EtagToNotMatch = "\"0123456789abcdef0123456789abcdef\"";
            r.ByteRange = new ByteRange("bytes=0-9");
        });
        var got = ((int)fresh.HttpStatusCode, await S3Fidelity.ReadBody(fresh), fresh.ETag);
        Ensure(
            got.Item1 == 206 && got.Item2.AsSpan().SequenceEqual(Body.AsSpan(0, 10)) && got.ETag == etag,
            $"control: a non-matching IfNoneMatch must honour the Range and answer 206 with the first "
            + $"10 bytes of {Py.Repr(Body)} and ETag {Py.Repr(etag)}; got {Py.Repr(got)}");
    }
}
