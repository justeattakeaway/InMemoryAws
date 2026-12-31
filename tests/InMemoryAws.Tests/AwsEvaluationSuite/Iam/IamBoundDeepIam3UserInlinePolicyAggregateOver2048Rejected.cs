// Translated from behavioral/iam/check_iam_bound_deep_iam_3_user_inline_policy_aggregate_over_2048_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.iam-bound-deep-iam-3-user-inline-policy-aggregate-over-2048-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class IamBoundDeepIam3UserInlinePolicyAggregateOver2048Rejected
{
    private const string Check = "iam-bound-deep-iam-3-user-inline-policy-aggregate-over-2048-rejected";

    // IAM quotas reference: "User policy size: 2,048 characters" -- the AGGREGATE of all of a user's
    // inline policies, NOT adjustable, so a fixed API constant. Whitespace and policy names do not count.
    private const int UserPolicySize = 2048;

    /// <summary>
    /// The 2,048-character user inline-policy limit is an aggregate: policies of 1,000 + 1,048 characters
    /// are accepted, a third one and growing the second to 1,049 fail with the exact LimitExceeded and
    /// change nothing, and shrinking the second to 848 makes room for the same third policy.
    /// </summary>
    [Test]
    [DisplayName("iam.iam-bound-deep-iam-3-user-inline-policy-aggregate-over-2048-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-psa-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => DeleteUserFully(iam, user));

        var docA = PolicyOfLength(1000);
        var docB = PolicyOfLength(1048);
        var docC = PolicyOfLength(200);
        Ensure(1000 + 1048 == UserPolicySize, "construction: a + b must fill the limit exactly");

        async Task Put(string name, JsonNode? doc)
        {
            await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user, PolicyName = name, PolicyDocument = DumpsCompact(doc) });
        }

        async Task<JsonNode?> Read(string name)
        {
            return AsDoc(
                Document((await iam.GetUserPolicyAsync(new GetUserPolicyRequest { UserName = user, PolicyName = name })).PolicyDocument)?.DeepClone());
        }

        // ---- positive: two policies summing to exactly the limit are both accepted ----
        await Put("a", docA?.DeepClone());
        await Put("b", docB?.DeepClone());
        Ensure((await UserPolicyNames(iam, user)).SequenceEqual(["a", "b"]), $"after a+b: {Py.Repr(await UserPolicyNames(iam, user))}");

        // ---- negative: a third, small policy pushes the aggregate over the limit ----
        var (code, message) = await Rejection(() => Put("c", docC?.DeepClone()), "PutUserPolicy(c, aggregate 2248)");
        Ensure(code == "LimitExceeded", $"third policy over the aggregate returned {Py.Repr(code)}, expected 'LimitExceeded'");
        var expected = $"Maximum policy size of 2048 bytes exceeded for user {user}";
        Ensure(message == expected, $"message: expected {Py.Repr(expected)}, got {Py.Repr(message)}");
        var names = await UserPolicyNames(iam, user);
        Ensure(names.SequenceEqual(["a", "b"]), $"rejected policy 'c' left state behind: ListUserPolicies={Py.Repr(names)}");

        // ---- negative: growing b by one character is rejected and b is untouched ----
        (code, message) = await Rejection(() => Put("b", PolicyOfLength(1049)), "PutUserPolicy(b -> 1049, aggregate 2049)");
        Ensure(code == "LimitExceeded", $"growing b over the aggregate returned {Py.Repr(code)}, expected 'LimitExceeded'");
        expected = $"Maximum policy size of 2048 bytes exceeded for user {user}";
        Ensure(message == expected, $"message: expected {Py.Repr(expected)}, got {Py.Repr(message)}");
        Ensure(Py.Equal(await Read("b"), docB), "the rejected grow modified stored policy 'b'");

        // ---- positive: shrinking b frees exactly the room the same third policy needs ----
        var docBSmall = PolicyOfLength(848);
        Ensure(1000 + 848 + 200 == UserPolicySize, "construction: a + small b + c must fill the limit exactly");
        await Put("b", docBSmall?.DeepClone());
        await Put("c", docC?.DeepClone());
        names = await UserPolicyNames(iam, user);
        Ensure(names.SequenceEqual(["a", "b", "c"]), $"after shrink + c: {Py.Repr(names)}");
        Ensure(Py.Equal(await Read("a"), docA), "policy 'a' changed");
        Ensure(Py.Equal(await Read("b"), docBSmall), "policy 'b' did not take the shrunk document");
        Ensure(Py.Equal(await Read("c"), docC), "policy 'c' did not read back intact");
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
    private static async Task<(string, string)> Rejection(Func<Task> fn, string what)
    {
        try
        {
            await fn();
        }
        catch (AmazonServiceException e)
        {
            return (e.ErrorCode, e.Message);
        }

        throw Fail($"{what} was expected to be rejected but SUCCEEDED");
    }
}
