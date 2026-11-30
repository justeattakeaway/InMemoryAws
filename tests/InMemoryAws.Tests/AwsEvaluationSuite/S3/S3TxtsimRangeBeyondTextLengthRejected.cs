// Translated from behavioral/s3/check_s3_txtsim_range_beyond_text_length_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3TxtSimEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-txtsim-range-beyond-text-length-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TxtsimRangeBeyondTextLengthRejected
{
    /// <summary>
    /// A Range on a zero-byte text file is InvalidRange (416) on both GetObject and HeadObject --
    /// there is no byte 0 of nothing -- while a plain GET with no Range still answers 200 with the
    /// empty body, so the refusal is attributable to the Range alone, not to the object being empty.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-txtsim-range-beyond-text-length-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var name = await MakeBucket(ctx, FidelityContext.UniqueName("sim2real-txtsim-") + "-target");
        var s3 = ctx.S3;
        const string key = "empty.txt";
        await Put(s3, name, key, []);

        using (var control = await S3Fidelity.GetObject(s3, name, key))
        {
            var gotControl = ((int)control.HttpStatusCode, await S3Fidelity.ReadBody(control), control.ContentRange);
            Ensure(
                gotControl.Item1 == 200 && gotControl.Item2.Length == 0 && gotControl.ContentRange is null,
                "control: a plain GET of the zero-byte object must be 200 with an empty body and no "
                + $"Content-Range; got {Py.Repr(gotControl)}");
        }

        var got = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, name, key, r => r.ByteRange = new ByteRange("bytes=0-0")), UnexpectedSuccess);
        Ensure(
            (got.Code, got.Message, got.Status) == ("InvalidRange", "The requested range is not satisfiable", 416),
            $"a Range on a zero-byte object must be InvalidRange/416 with the exact message; got {Py.Repr((got.Code, got.Message, got.Status))}");

        var headStatus = (await S3Fidelity.BotoError(() => S3Fidelity.HeadObject(s3, name, key, r => r.Range = "bytes=0-0"), UnexpectedSuccess)).Status;
        Ensure(headStatus == 416, $"HeadObject with the same Range on the zero-byte object must also be 416; got {Py.Repr(headStatus)}");
    }
}
