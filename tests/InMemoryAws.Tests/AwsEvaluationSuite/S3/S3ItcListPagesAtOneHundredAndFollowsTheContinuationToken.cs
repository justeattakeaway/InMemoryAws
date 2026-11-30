// Translated from behavioral/s3/check_s3_itc_list_pages_at_one_hundred_and_follows_the_continuation_token.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-list-pages-at-one-hundred-and-follows-the-continuation-token</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcListPagesAtOneHundredAndFollowsTheContinuationToken
{
    /// <summary>
    /// List returns 100 configurations per page, then the rest behind NextContinuationToken.
    /// Of 105 configurations the first page holds 100 and a token, the second the last five; the pages are
    /// disjoint and Id-sorted, so a caller following the token by hand sees every configuration once.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-list-pages-at-one-hundred-and-follows-the-continuation-token")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-pg-");
        var ids = Enumerable.Range(0, 105).Select(i => $"cfg-{i:D3}").ToList();
        foreach (var cid in ids)
        {
            await S3Fidelity.PutTiering(s3, bucket, S3Fidelity.Tiering(cid, "Enabled", null, (90, "ARCHIVE_ACCESS")));
        }

        var first = S3Fidelity.Boto(await S3Fidelity.ListTieringPage(s3, bucket));
        var page1 = PageIds(first);
        Ensure(page1.Count == 100, $"the first page must hold exactly 100 configurations; it holds {page1.Count}");
        Ensure(
            Equals(first.GetValueOrDefault("IsTruncated"), true),
            $"105 configurations cannot fit one page; IsTruncated={Py.Repr(first.GetValueOrDefault("IsTruncated"))}");
        var token = first.GetValueOrDefault("NextContinuationToken") as string;
        Ensure(
            !string.IsNullOrEmpty(token),
            $"a truncated page must carry NextContinuationToken; keys are {Py.Repr(first.Keys.Order(StringComparer.Ordinal).ToList())}");
        var second = S3Fidelity.Boto(await S3Fidelity.ListTieringPage(s3, bucket, token));
        var page2 = PageIds(second);
        Ensure(page2.SequenceEqual(ids[100..]), $"the second page must hold the last five Ids {Py.Repr(ids[100..])}; got {Py.Repr(page2)}");
        Ensure(
            Equals(second.GetValueOrDefault("IsTruncated"), false),
            $"the last page must not be truncated; got {Py.Repr(second.GetValueOrDefault("IsTruncated"))}");
        Ensure(Equals(second.GetValueOrDefault("ContinuationToken"), token), "the second page must echo the token it was asked with");
        Ensure(
            !second.ContainsKey("NextContinuationToken"),
            $"the last page carries no next token; got {Py.Repr(second.GetValueOrDefault("NextContinuationToken"))}");
        Ensure(page1.Concat(page2).SequenceEqual(ids), "the two pages together must be every Id once, in Id order");
    }

    /// <summary><c>[e["Id"] for e in page.get("IntelligentTieringConfigurationList") or []]</c>.</summary>
    private static List<string> PageIds(Dictionary<string, object?> page) =>
        [.. (page.GetValueOrDefault("IntelligentTieringConfigurationList") as List<object?> ?? []).Select(e => (string)((Dictionary<string, object?>)e!)["Id"]!)];
}
