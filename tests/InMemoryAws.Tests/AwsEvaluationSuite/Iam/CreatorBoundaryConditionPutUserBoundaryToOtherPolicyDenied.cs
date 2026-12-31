// Translated from behavioral/iam/check_creator_boundary_condition_put_user_boundary_to_other_policy_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.creator-boundary-condition-put-user-boundary-to-other-policy-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreatorBoundaryConditionPutUserBoundaryToOtherPolicyDenied
{
    private const string Check = "creator-boundary-condition-put-user-boundary-to-other-policy-denied";

    private static readonly List<Tag> Tag = [new Tag { Key = "sim2real", Value = Check }];

    private static readonly Regex Trailer = new Regex(@"\. Go to (?<url>\S+) for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: (?<auth>[0-9a-z]{16,64})\Z", RegexOptions.CultureInvariant);

    /// <summary>
    /// A delegate whose own boundary allows iam:PutUserPermissionsBoundary only for one named policy is
    /// refused AccessDenied when setting another policy, and the user's boundary stays unset.
    /// </summary>
    [Test]
    [DisplayName("iam.creator-boundary-condition-put-user-boundary-to-other-policy-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var branch = $"/{FidelityContext.UniqueName("sim2real-cbp-")}/";

        var approved = await Policy(
            ctx,
            iam,
            "sim2real-cbp-approved-",
            new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:ListUsers", ["Resource"] = "*" }));
        var other = await Policy(
            ctx,
            iam,
            "sim2real-cbp-other-",
            new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:ListGroups", ["Resource"] = "*" }));
        var limit = await Policy(
            ctx,
            iam,
            "sim2real-cbp-limit-",
            new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "iam:PutUserPermissionsBoundary",
                ["Resource"] = "*",
                ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["iam:PermissionsBoundary"] = approved } },
            }));

        // Two users the delegate manages, both created here without any boundary.
        List<string> subjects = [];

        foreach (var stem in new[] { "sim2real-cbp-twin-", "sim2real-cbp-subj-" })
        {
            var name = FidelityContext.UniqueName(stem);
            await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Path = branch, Tags = Tag });
            ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }), "NoSuchEntity"));
            // A boundary set during the check must go before its user can be deleted.
            ctx.OnCleanup(Teardown(
                () => iam.DeleteUserPermissionsBoundaryAsync(new DeleteUserPermissionsBoundaryRequest { UserName = name }),
                "NoSuchEntity"));
            subjects.Add(name);
        }

        var (twin, subject) = (subjects[0], subjects[1]);

        var delegateValue = FidelityContext.UniqueName("sim2real-cbp-delegate-");
        var delegateArn = (await iam.CreateUserAsync(new CreateUserRequest { UserName = delegateValue, PermissionsBoundary = limit, Tags = Tag })).User.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = delegateValue }), "NoSuchEntity"));
        Ensure(
            Py.FullMatch($@"arn:[^:]+:iam::{ctx.Account}:user/{Regex.Escape(delegateValue)}", delegateArn).Success,
            $"CreateUser answered Arn {Py.Repr(delegateArn)}");
        var partition = delegateArn.Split(":").ToList()[1];
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = delegateValue,
            PolicyName = "sim2real-cbp-manage",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "iam:PutUserPermissionsBoundary",
                    ["Resource"] = $"arn:{partition}:iam::{ctx.Account}:user{branch}*",
                }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = delegateValue, PolicyName = "sim2real-cbp-manage" }),
            "NoSuchEntity"));
        var secret = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = delegateValue })).AccessKey;
        ctx.OnCleanup(Teardown(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = delegateValue, AccessKeyId = secret.AccessKeyId }),
            "NoSuchEntity"));
        var asDelegate = ctx.IamClient(credentials: new BasicAWSCredentials(secret.AccessKeyId, secret.SecretAccessKey));

        // Positive control on the twin: the approved policy is accepted.
        await AfterPropagation(
            ctx,
            () => asDelegate.PutUserPermissionsBoundaryAsync(new PutUserPermissionsBoundaryRequest
            {
                UserName = twin,
                PermissionsBoundary = approved,
            }));
        var twinBoundary = await BoundaryOf(iam, twin, approved);
        Ensure(twinBoundary == approved, $"the twin's boundary reads {Py.Repr(twinBoundary)}");

        // Break one thing: the other policy, which the delegate's own boundary does not allow.
        var (code, message) = await Denied(() => KeyLag(() => asDelegate.PutUserPermissionsBoundaryAsync(new PutUserPermissionsBoundaryRequest
        {
            UserName = subject,
            PermissionsBoundary = other,
        })));
        Ensure(code == "AccessDenied", $"PutUserPermissionsBoundary with the other policy: {Py.Repr(code)}");
        var lead = $"User: {delegateArn} is not authorized to perform: iam:PutUserPermissionsBoundary on resource: user {subject} because no permissions boundary allows the iam:PutUserPermissionsBoundary action";
        var want = lead + ConsolePointer(message);
        Ensure((code, message) == ("AccessDenied", want), $"PutUserPermissionsBoundary with the other policy answered {Py.Repr((code, message))}");
        var untouched = (await iam.GetUserAsync(new GetUserRequest { UserName = subject })).User.PermissionsBoundary;
        Ensure(untouched is null, $"the refused call left the subject's boundary as {Py.Repr(untouched)}");

        // Restore: the identical call naming the approved policy succeeds on the same user.
        await KeyLag(() => asDelegate.PutUserPermissionsBoundaryAsync(new PutUserPermissionsBoundaryRequest
        {
            UserName = subject,
            PermissionsBoundary = approved,
        }));
        var fixedValue = await BoundaryOf(iam, subject, approved);
        Ensure(fixedValue == approved, $"after the approved call the subject's boundary reads {Py.Repr(fixedValue)}");
    }

    /// <summary>
    /// (code, message) of a refused call; a call that is accepted raises.
    /// </summary>
    private static Task<(string Code, string Message)> Denied<T>(Func<Task<T>> call) =>
        IamFidelity.Error(call, outValue => $"expected a refusal, the call was accepted: {Py.Repr(outValue)}");

    /// <summary>
    /// The authorization-details pointer an access denial ends with: an https IAM console page in the
    /// region its host names, linking the authorization id the text closes on.
    /// </summary>
    private static string ConsolePointer(string message)
    {
        var part = Py.Search(Trailer, message ?? "");
        Ensure(part.Success, $"no authorization-details pointer closes the denial: {Py.Repr(message)}");
        var auth = part.Groups["auth"].Value;
        var url = new Uri(part.Groups["url"].Value);
        var labels = url.Host.Split('.');
        var shape = (url.Scheme, labels.ElementAtOrDefault(1), url.AbsolutePath, url.Fragment, url.Query);
        Ensure(
            shape == ("https", "console", "/iam/home", $"#/authorization-details/{auth}", $"?region={labels[0]}"),
            $"the denial links {Py.Repr(part.Groups["url"].Value)}");
        return $". Go to {part.Groups["url"].Value} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {auth}";
    }

    /// <summary>
    /// Run `call`, retrying a bounded number of times while new credentials or grants settle.
    /// </summary>
    private static async Task<T> AfterPropagation<T>(FidelityContext ctx, Func<Task<T>> call)
    {
        double? left = ctx.TimeLeftSeconds;
        var giveUp = FidelityTime.Monotonic() + (left is null ? 120.0 : Math.Max(10.0, Math.Min(120.0, left!.Value - 90.0)));
        var nap = 1.0;

        foreach (var _ in Enumerable.Range(0, 10))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode is not ("InvalidClientTokenId" or "AccessDenied"))
                {
                    throw;
                }

                if (FidelityTime.Monotonic() > giveUp)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(nap));
            nap = Math.Min(nap * 2, 16.0);
        }

        throw Fail("the delegated credentials never became effective in 10 tries");
    }

    /// <summary>
    /// The user's boundary ARN, re-read a bounded number of times until it reads `expected`.
    /// </summary>
    private static async Task<string?> BoundaryOf(AmazonIdentityManagementServiceClient iam, string user, string? expected)
    {
        string? seen = null;

        foreach (var attempt in Enumerable.Range(0, 8))
        {
            seen = (await iam.GetUserAsync(new GetUserRequest { UserName = user })).User.PermissionsBoundary?.PermissionsBoundaryArn;

            if (seen == expected)
            {
                return seen;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2.0, attempt), 8.0)));
        }

        return seen;
    }

    private static async Task<string> Policy(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string stem, JsonNode? statements)
    {
        var name = FidelityContext.UniqueName(stem);
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = name,
            PolicyDocument = Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = statements?.DeepClone() }),
            Tags = Tag,
        })).Policy.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }), "NoSuchEntity"));
        Ensure(Py.FullMatch($@"arn:[^:]+:iam::{ctx.Account}:policy/{Regex.Escape(name)}", arn).Success, $"CreatePolicy answered Arn {Py.Repr(arn)}");
        return arn;
    }

    /// <summary>
    /// `call()`, retried a bounded number of times while IAM still reports the new key unknown or denies
    /// without naming a reason, as it does before the caller's policies have settled.
    /// </summary>
    private static async Task<T> KeyLag<T>(Func<Task<T>> call)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;
                var unsettled = err.ErrorCode == "InvalidClientTokenId" || (err.ErrorCode == "AccessDenied" && !err.Message.Contains(" because ", StringComparison.Ordinal));

                if (!unsettled || attempt == 9)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2.0, attempt), 16.0)));
        }

        throw Fail("the new access key was never accepted");
    }
}
