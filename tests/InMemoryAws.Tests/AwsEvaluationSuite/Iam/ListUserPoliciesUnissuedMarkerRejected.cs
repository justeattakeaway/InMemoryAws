// Translated from behavioral/iam/check_list_user_policies_unissued_marker_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-user-policies-unissued-marker-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListUserPoliciesUnissuedMarkerRejected
{
    private const string Check = "list-user-policies-unissued-marker-rejected";

    private static readonly Regex UserArn = new Regex(@"^arn:aws[\w-]*:iam::\d{12}:user/.+$", RegexOptions.CultureInvariant);
    // Well-formed for the Marker member (printable, 1-320 chars) but never returned by any listing.
    private const string Unissued = "resume-from-here-0001";

    /// <summary>
    /// ListUserPolicies refuses a Marker it never issued with ValidationError, while the Marker its own
    /// truncated page returned resumes the listing of the same user.
    /// </summary>
    [Test]
    [DisplayName("iam.list-user-policies-unissued-marker-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-upolmk-");
        var created = (await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Tags = [new Tag { Key = "sim2real", Value = Check }] })).User;
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity"));
        Ensure(Py.MatchStart(UserArn, created.Arn).Success, $"CreateUser returned an Arn of unexpected shape: {Py.Repr(created.Arn)}");

        var doc = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Deny", ["Action"] = "s3:DeleteBucket", ["Resource"] = "*" }),
        });
        List<string> names = ["guard-a", "guard-b"];

        foreach (var policy in names)
        {
            await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user, PolicyName = policy, PolicyDocument = doc });
            ctx.OnCleanup(Teardown(
                () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = policy }),
                "NoSuchEntity"));
        }

        var deadline = FidelityTime.Monotonic() + WaitBudget(ctx);

        while (true)
        {
            var visible = ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user })).PolicyNames ?? []).Order(StringComparer.Ordinal).ToList();

            if (visible.SequenceEqual(names))
            {
                break;
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail($"an unpaged ListUserPolicies never showed {Py.Repr(names)}; last {Py.Repr(visible)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        var first = await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user, MaxItems = 1 });
        Ensure(
            first.IsTruncated!.Value == true && !string.IsNullOrEmpty(first.Marker),
            $"a MaxItems=1 page over two policies returned no continuation: {Py.Repr(first)}");
        var rest = await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user, Marker = first.Marker });
        Ensure(
            ((List<string>)[.. (first.PolicyNames ?? []), .. (rest.PolicyNames ?? [])]).Order(StringComparer.Ordinal).ToList().SequenceEqual(names),
            $"the issued Marker resumed to {Py.Repr((rest.PolicyNames ?? []))} after {Py.Repr((first.PolicyNames ?? []))}");

        var got = await Refusal(() => iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user, Marker = Unissued }));
        Ensure(got == ("ValidationError", "Invalid Marker."), $"an unissued Marker was answered with {Py.Repr(got)}");

        var after = await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user });
        Ensure(
            (after.PolicyNames ?? []).Order(StringComparer.Ordinal).ToList().SequenceEqual(names),
            $"after the refused call the user lists {Py.Repr((after.PolicyNames ?? []))}, expected {Py.Repr(names)}");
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
