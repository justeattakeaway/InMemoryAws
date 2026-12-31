// Translated from behavioral/iam/check_iam_bound_deep_iam_3_user_inline_policy_over_2048_significant_chars_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.iam-bound-deep-iam-3-user-inline-policy-over-2048-significant-chars-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class IamBoundDeepIam3UserInlinePolicyOver2048SignificantCharsRejected
{
    private const string Check = "iam-bound-deep-iam-3-user-inline-policy-over-2048-significant-chars-rejected";

    // IAM quotas reference: "User policy size: 2,048 characters" (aggregate of a user's inline
    // policies) -- NOT adjustable, so a fixed API constant. IAM does not count whitespace toward it.
    private const int UserPolicySize = 2048;

    /// <summary>
    /// PutUserPolicy counts the 2,048-character user limit without whitespace: 2,049 characters fail with
    /// the exact LimitExceeded and store nothing, 2,048 padded to over 6 KB are accepted and read back
    /// intact, and replacing that policy with the 2,049-character one fails the same way and keeps it.
    /// </summary>
    [Test]
    [DisplayName("iam.iam-bound-deep-iam-3-user-inline-policy-over-2048-significant-chars-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-psu-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => DeleteUserFully(iam, user));

        var overText = WithWhitespace(PolicyOfLength(UserPolicySize + 1));
        Ensure(SignificantLength(overText) == UserPolicySize + 1, "construction: over document size");

        // ---- negative on an empty user: 2,049 significant chars is REJECTED ----
        var (code, message) = await Rejection(
            () => iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user, PolicyName = "over", PolicyDocument = overText }),
            "PutUserPolicy(2049 significant chars, empty user)");
        Ensure(code == "LimitExceeded", $"PutUserPolicy over the user limit returned {Py.Repr(code)}, expected 'LimitExceeded'");
        var expected = $"Maximum policy size of 2048 bytes exceeded for user {user}";
        Ensure(message == expected, $"message: expected {Py.Repr(expected)}, got {Py.Repr(message)}");
        var names = await UserPolicyNames(iam, user);
        Ensure(names.Count == 0, $"rejected inline policy left state behind: ListUserPolicies={Py.Repr(names)}");

        // ---- positive control: exactly 2,048 significant chars + ~4 KB whitespace is ACCEPTED ----
        var atDoc = PolicyOfLength(UserPolicySize);
        var atText = WithWhitespace(atDoc);
        Ensure(
            SignificantLength(atText) == UserPolicySize && atText.Length > UserPolicySize + 4000,
            $"construction: {Py.Repr(SignificantLength(atText))} significant / {Py.Repr(atText.Length)} raw");
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user, PolicyName = "at-limit", PolicyDocument = atText });
        var got = AsDoc(
            Document((await iam.GetUserPolicyAsync(new GetUserPolicyRequest { UserName = user, PolicyName = "at-limit" })).PolicyDocument)?.DeepClone());
        Ensure(Py.Equal(got, atDoc), "GetUserPolicy did not read back the 2,048-character policy intact");

        // ---- negative on replace: the same name with 2,049 significant chars is REJECTED ----
        (code, message) = await Rejection(
            () => iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user, PolicyName = "at-limit", PolicyDocument = overText }),
            "PutUserPolicy(replace with 2049 significant chars)");
        Ensure(code == "LimitExceeded", $"replacing with an oversize document returned {Py.Repr(code)}, expected 'LimitExceeded'");
        expected = $"Maximum policy size of 2048 bytes exceeded for user {user}";
        Ensure(message == expected, $"message: expected {Py.Repr(expected)}, got {Py.Repr(message)}");
        names = await UserPolicyNames(iam, user);
        Ensure(names.SequenceEqual(["at-limit"]), $"ListUserPolicies after the rejected replace: {Py.Repr(names)}");
        var still = AsDoc(
            Document((await iam.GetUserPolicyAsync(new GetUserPolicyRequest { UserName = user, PolicyName = "at-limit" })).PolicyDocument)?.DeepClone());
        Ensure(Py.Equal(still, atDoc), "the rejected replace modified the stored 2,048-character policy");
    }

    private static async Task<List<string>> UserPolicyNames(AmazonIdentityManagementServiceClient iam, string user)
    {
        var found = new List<string>();
        await foreach (var page in iam.Paginators.ListUserPolicies(new ListUserPoliciesRequest { UserName = user }).Responses)
        {
            foreach (var n in (page.PolicyNames ?? []))
            {
                found.Add(n);
            }
        }

        return found.Order(StringComparer.Ordinal).ToList();
    }

    private static async Task DeleteUserFully(AmazonIdentityManagementServiceClient iam, string user)
    {
        List<string> names = default!;
        try
        {
            names = await UserPolicyNames(iam, user);
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode == "NoSuchEntity")
            {
                return;
            }

            throw;
        }

        foreach (var n in names)
        {
            await Ignore(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = n }), "NoSuchEntity");
        }

        await Ignore(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity");
    }

    private static JsonNode? AsDoc(JsonNode? value)
    {
        if (value is JsonObject)
        {
            return value;
        }

        return JsonNode.Parse(Uri.UnescapeDataString(value!.GetValue<string>()));
    }

    /// <summary>
    /// Return the ClientError (code, message) of fn().
    /// </summary>
    private static async Task<(string, string)> Rejection<T>(Func<Task<T>> fn, string what, Action<T>? onAccept = null)
    {
        T resp = default!;
        try
        {
            resp = await fn();
        }
        catch (AmazonServiceException e)
        {
            return (e.ErrorCode, e.Message);
        }

        if (onAccept is not null)
        {
            onAccept(resp);
        }

        throw Fail($"{what} was expected to be rejected but SUCCEEDED");
    }
}
