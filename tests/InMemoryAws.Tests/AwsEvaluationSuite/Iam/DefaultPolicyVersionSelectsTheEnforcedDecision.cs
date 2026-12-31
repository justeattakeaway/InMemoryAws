// Translated from behavioral/iam/check_default_policy_version_selects_the_enforced_decision.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.default-policy-version-selects-the-enforced-decision</summary>
[Category("AwsEvaluationSuite")]
public sealed class DefaultPolicyVersionSelectsTheEnforcedDecision
{
    // An AccessDenied ends with a pointer to a server-minted, per-request authorization id, given
    // twice (in a console URL and on its own); every other character is pinned.
    private const string AuthzTail = "\\. Go to https://[a-z0-9-]+\\.console\\.aws\\.amazon\\.com/iam/home\\?region=[a-z0-9-]+#/authorization-details/(\\w+) for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \\1";

    /// <summary>
    /// Only the default policy version is enforced: making a version without the grant the default makes
    /// the real signed call fail with AccessDenied and the exact message, moving the default back restores
    /// it, and the version list then holds v1 as default and v2 with its own statement unchanged.
    /// </summary>
    [Test]
    [DisplayName("iam.default-policy-version-selects-the-enforced-decision")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-behav-defver-user-");

        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }));
        var userArn = (await iam.GetUserAsync(new GetUserRequest { UserName = user })).User.Arn;

        var v1Document = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:GetUser", ["Resource"] = userArn }),
        });
        var policy = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-behav-defver-pol-"),
            PolicyDocument = v1Document,
            Description = "sim2real default-policy-version enforcement check",
            Tags = [new Tag { Key = "sim2real", Value = "default-policy-version-selects-the-enforced-decision" }],
        })).Policy;
        var policyArn = policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }));
        var v1 = policy.DefaultVersionId;

        await iam.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = user, PolicyArn = policyArn });
        ctx.OnCleanup(() => iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = user, PolicyArn = policyArn }));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = key.AccessKeyId }));
        var asUser = ctx.IamClient(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));

        // --- Positive control on v1: the grant is live. IAM replicates the key AND the attachment
        // per-replica and reports neither as effective, so the wait is a bounded poll on the granted
        // call itself; it raises rather than skipping if it never converges.
        var onV1 = await Poll(
            () => ErrorCode(() => asUser.GetUserAsync(new GetUserRequest { UserName = user })),
            c => c == "UNEXPECTED_SUCCESS",
            BudgetS(ctx, 90.0),
            intervalS: 3,
            description: "v1's grant becomes effective for the minted key on a real signed call");
        Ensure(onV1 == "UNEXPECTED_SUCCESS", $"v1 grants iam:GetUser and is the default, so the real signed call must succeed; got {Py.Repr(onV1)}");

        // --- Break exactly one thing: a v2 that omits iam:GetUser, promoted to default.
        var v2Document = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:GetAccountSummary", ["Resource"] = "*" }),
        });
        var v2 = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
        {
            PolicyArn = policyArn,
            PolicyDocument = v2Document,
            SetAsDefault = true,
        })).PolicyVersion.VersionId;
        ctx.OnCleanup(() => RestoreV1AndDropV2(iam, policyArn, v1, v2));

        var defaultNow = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = policyArn })).Policy.DefaultVersionId;
        Ensure(
            defaultNow == v2,
            $"the default flag must observably have MOVED before its effect is used: GetPolicy reports {Py.Repr(defaultNow)}, expected {Py.Repr(v2)}");

        var onV2 = await Poll(
            () => ErrorCode(() => asUser.GetUserAsync(new GetUserRequest { UserName = user })),
            c => c == "AccessDenied",
            BudgetS(ctx, 90.0),
            intervalS: 3,
            description: "promoting v2 to default withdraws the grant on the real signed call");
        Ensure(
            onV2 == "AccessDenied",
            $"v2 is the default and omits iam:GetUser, so the real signed call must be refused with exactly AccessDenied; got {Py.Repr(onV2)} -- an emulator enforcing the union of all versions, or always v1, fails here");
        var onV2Msg = await DenialMessage(() => asUser.GetUserAsync(new GetUserRequest { UserName = user }));
        Ensure(
            onV2Msg.Contains("is not authorized to perform: iam:GetUser", StringComparison.Ordinal),
            $"the denial must name the refused action iam:GetUser; got {Py.Repr(onV2Msg)}");
        Ensure(
            onV2Msg == ExpectedDenial(
                onV2Msg,
                $"User: {userArn} is not authorized to perform: iam:GetUser on resource: user {user} because no identity-based policy allows the iam:GetUser action"),
            $"expected the exact AccessDenied message AWS returns, got {Py.Repr(onV2Msg)}");

        // --- Reverse it: the default flag is a pointer, and moving it back restores the outcome.
        await iam.SetDefaultPolicyVersionAsync(new SetDefaultPolicyVersionRequest { PolicyArn = policyArn, VersionId = v1 });
        var backOnV1 = await Poll(
            () => ErrorCode(() => asUser.GetUserAsync(new GetUserRequest { UserName = user })),
            c => c == "UNEXPECTED_SUCCESS",
            BudgetS(ctx, 90.0),
            intervalS: 3,
            description: "moving the default back to v1 restores the grant");
        Ensure(backOnV1 == "UNEXPECTED_SUCCESS", $"restoring v1 as the default must restore the real signed call; got {Py.Repr(backOnV1)}");

        // --- The rollback moved a pointer; it did not rewrite history.
        var versions = await Versions(iam, policyArn);
        Ensure(
            versions.Keys.ToHashSet().SetEquals([v1, v2]),
            $"both versions must still exist after the rollback: the paginated list reports {Py.Repr(versions.Keys.Order(StringComparer.Ordinal).ToList())}, expected {Py.Repr(new[]
            {
                v1,
                v2,
            }.Order(StringComparer.Ordinal).ToList())}");
        Ensure(
            versions[v1] && !versions[v2],
            $"exactly v1 must carry the default flag after the rollback; the list reports {Py.Repr(versions)}");
        JsonNode? kept = Document((await iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = policyArn, VersionId = v2 })).PolicyVersion.Document);
        var keptActions = AsStatements(kept?.DeepClone())!.AsArray().Select(s => s!["Action"]).ToList();
        Ensure(
            Py.Equal(keptActions, new List<JsonNode?> { "iam:GetAccountSummary" }),
            $"v2's document must be unchanged by the rollback: expected ['iam:GetAccountSummary'], got {Py.Repr(keptActions)}");
    }

    /// <summary>
    /// `head` followed by the authorization-details pointer that ends `message`: the pointer's region and
    /// per-request authorization id are the only parts read back from it.
    /// </summary>
    private static string ExpectedDenial(string message, string head)
    {
        var found = Py.Search(AuthzTail + @"\Z", message ?? "");
        return head + (found.Success ? found.Value : ". Go to <authorization-details pointer>");
    }

    /// <summary>
    /// A poll's timeout, bounded by the runner's remaining time so the poll fails with its own message.
    /// </summary>
    private static double BudgetS(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return Math.Max(1.0, Math.Min(capS, (left ?? capS) - 5.0));
    }

    /// <summary>
    /// The captured AWS error code, or a sentinel that cannot be mistaken for one on success.
    /// </summary>
    private static async Task<string> ErrorCode(Func<Task> fn)
    {
        try
        {
            await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc.ErrorCode;
        }

        return "UNEXPECTED_SUCCESS";
    }

    private static async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS, string description)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var last = await probe();

        while (!predicate(last))
        {
            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"{description} not reached within {timeoutS}s; last observation {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            last = await probe();
        }

        return last;
    }

    /// <summary>
    /// Every version of the policy, paginated, as {VersionId: IsDefaultVersion}.
    /// </summary>
    private static async Task<Dictionary<string, bool>> Versions(AmazonIdentityManagementServiceClient iam, string policyArn)
    {
        var outValue = new Dictionary<string, bool>();

        await foreach (var page in iam.Paginators.ListPolicyVersions(new ListPolicyVersionsRequest { PolicyArn = policyArn }).Responses)
        {
            foreach (var v in (page.Versions ?? []))
            {
                outValue[v.VersionId] = v.IsDefaultVersion!.Value;
            }
        }

        return outValue;
    }

    /// <summary>
    /// Undo the create of v2. A non-default version is deletable; the default one is not, so the default is
    /// moved back to v1 first. Tolerates the body having already done both.
    /// </summary>
    private static async Task RestoreV1AndDropV2(AmazonIdentityManagementServiceClient iam, string policyArn, string v1, string v2)
    {
        try
        {
            await iam.SetDefaultPolicyVersionAsync(new SetDefaultPolicyVersionRequest { PolicyArn = policyArn, VersionId = v1 });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode is not ("NoSuchEntity" or "InvalidInput"))
            {
                throw;
            }
        }

        try
        {
            await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = policyArn, VersionId = v2 });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// Error.Message of a call real AWS refuses; an unexpected SUCCESS raises.
    /// </summary>
    private static async Task<string> DenialMessage<T>(Func<Task<T>> fn)
    {
        T result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc.Message ?? "";
        }

        throw Fail($"real AWS refuses this call, but it SUCCEEDED and returned {Py.Repr(result)}");
    }

    /// <summary>
    /// GetPolicyVersion returns the document URL-encoded or already decoded, depending on the client's
    /// decoding; normalise both to a statement list rather than doing string surgery.
    /// </summary>
    private static JsonNode? AsStatements(JsonNode? document)
    {
        if (Py.IsString(document))
        {
            document = JsonNode.Parse(Uri.UnescapeDataString(document!.GetValue<string>()));
        }

        JsonNode? statements = document!["Statement"];
        return statements is JsonArray ? statements : new JsonArray((JsonNode?)statements?.DeepClone());
    }
}
