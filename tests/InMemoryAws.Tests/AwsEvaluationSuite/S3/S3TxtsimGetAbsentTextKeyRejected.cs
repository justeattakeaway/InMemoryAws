// Translated from behavioral/s3/check_s3_txtsim_get_absent_text_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.S3TxtSimEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-txtsim-get-absent-text-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TxtsimGetAbsentTextKeyRejected
{
    private static byte[] Body => "sample text file uploaded to S3."u8.ToArray();

    /// <summary>
    /// The exact messages AWS returns: GetObject's error body names the key; a bodiless HeadObject
    /// 404 carries only the HTTP reason phrase.
    /// </summary>
    private const string NoSuchKeyMsg = "The specified key does not exist.";
    private const string Head404Msg = "Not Found";

    /// <summary>
    /// A bare basename does not shadow-match a key seeded only under a prefix: GetObject and
    /// HeadObject on `sample.txt` are rejected even though `mydocuments/sample.txt` exists, and the
    /// rejected reads create nothing and leave the real key readable.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-txtsim-get-absent-text-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var name = await MakeBucket(ctx, FidelityContext.UniqueName("sim2real-txtsim-") + "-docs");
        var s3 = ctx.S3;
        await Put(s3, name, "mydocuments/sample.txt", Body);

        var (code, _, message) = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, name, "sample.txt"));
        Ensure(code == "NoSuchKey", $"GetObject on an absent key returned {Py.Repr(code)}; real AWS returns NoSuchKey");
        Ensure(message == NoSuchKeyMsg, $"NoSuchKey must carry S3's own message {Py.Repr(NoSuchKeyMsg)}; got {Py.Repr(message)}");
        var (headCode, _, headMessage) = await S3Fidelity.BotoError(() => S3Fidelity.HeadObject(s3, name, "sample.txt"));
        Ensure(headCode == "404", $"HeadObject on an absent key returned {Py.Repr(headCode)}; real AWS answers 404");
        Ensure(
            headMessage == Head404Msg,
            $"a bodiless HeadObject 404 carries only the reason phrase {Py.Repr(Head404Msg)}; got {Py.Repr(headMessage)}");
        var keys = await Keys(s3, name);
        Ensure(keys.SequenceEqual(["mydocuments/sample.txt"]), $"the rejected reads must not create anything; the bucket lists {Py.Repr(keys)}");

        var control = await S3Fidelity.GetBytes(s3, name, "mydocuments/sample.txt");
        Ensure(control.AsSpan().SequenceEqual(Body), $"the key that exists must still read back {Py.Repr(Body)}; got {Py.Repr(control)}");
    }
}
