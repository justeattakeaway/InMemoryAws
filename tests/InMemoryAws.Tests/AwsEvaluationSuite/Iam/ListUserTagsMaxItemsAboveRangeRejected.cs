// Translated from behavioral/iam/check_list_user_tags_max_items_above_range_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-user-tags-max-items-above-range-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListUserTagsMaxItemsAboveRangeRejected
{
    private const string Check = "list-user-tags-max-items-above-range-rejected";

    private static readonly Regex UserArn = new Regex(@"^arn:aws[\w-]*:iam::\d{12}:user/.+$", RegexOptions.CultureInvariant);
    private const int PageCap = 1000;

    /// <summary>
    /// ListUserTags accepts MaxItems at its 1000 ceiling and refuses 1001 with ValidationError, so a page
    /// size is bounded by the documented range rather than clamped.
    /// </summary>
    [Test]
    [DisplayName("iam.list-user-tags-max-items-above-range-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-utagcap-");
        var wanted = new Dictionary<string, string> { ["sim2real"] = Check, ["shelf"] = "upper" };
        var created = (await iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = user,
            Tags = (wanted.Select(x => (x.Key, x.Value))).Select(pair => new Tag { Key = pair.Item1, Value = pair.Item2 }).ToList(),
        })).User;
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity"));
        Ensure(Py.MatchStart(UserArn, created.Arn).Success, $"CreateUser returned an Arn of unexpected shape: {Py.Repr(created.Arn)}");

        var deadline = FidelityTime.Monotonic() + WaitBudget(ctx);

        while (true)
        {
            var visible = ((await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = user })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);

            if (Py.Equal(visible, wanted))
            {
                break;
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail($"an unpaged ListUserTags never showed {Py.Repr(wanted)}; last {Py.Repr(visible)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        var atCap = await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = user, MaxItems = PageCap });
        Dictionary<string, string> gotTags = (atCap.Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(Py.Equal(gotTags, wanted), $"MaxItems={PageCap} listed {Py.Repr(gotTags)}, expected {Py.Repr(wanted)}");
        Ensure(atCap.IsTruncated!.Value == false, $"a page of {PageCap} over two tags was truncated: {Py.Repr(atCap)}");

        var over = PageCap + 1;
        var got = await Refusal(() => iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = user, MaxItems = over }));
        var expected = ("ValidationError", $"1 validation error detected: Value at 'maxItems' failed to satisfy constraint: Member must have value less than or equal to {PageCap}");
        Ensure(got == expected, $"MaxItems={over} was answered with {Py.Repr(got)}, expected {Py.Repr(expected)}");
    }

    /// <summary>
    /// (code, message) of the refusal `fn` raises; an unexpected success raises instead.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be refused, but it returned {Py.Repr(result)}");

    private static double WaitBudget(FidelityContext ctx)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? 60.0 : Math.Max(10.0, Math.Min(90.0, left!.Value - 30.0));
    }
}
