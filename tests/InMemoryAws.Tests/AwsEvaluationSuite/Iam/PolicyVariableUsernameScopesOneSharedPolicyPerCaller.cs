// Translated from behavioral/iam/check_policy_variable_username_scopes_one_shared_policy_per_caller.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.policy-variable-username-scopes-one-shared-policy-per-caller</summary>
[Category("AwsEvaluationSuite")]
public sealed class PolicyVariableUsernameScopesOneSharedPolicyPerCaller
{
    private const string Check = "policy-variable-username-scopes-one-shared-policy-per-caller";

    private const string Variable = "${aws:username}";
    private const string Escalation = "sim2real-behav-var-explicit-cross-user";
    private static readonly List<Tag> Mark = [new Tag { Key = "sim2real", Value = Check }];

    /// <summary>
    /// One managed policy on `user/${aws:username}`, attached to two users, lets each list its own access
    /// keys and refuses each the other's with AccessDenied; the stored document keeps the literal variable,
    /// and an explicit cross-user grant lifts the refusal until it is deleted. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_variables.html
    /// </summary>
    [Test]
    [DisplayName("iam.policy-variable-username-scopes-one-shared-policy-per-caller")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var first = FidelityContext.UniqueName("sim2real-pvar-a-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = first, Path = "/", Tags = Mark });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = first }));
        var firstArn = (await iam.GetUserAsync(new GetUserRequest { UserName = first })).User.Arn;
        var account = firstArn.Split(":").ToList()[4];

        var second = FidelityContext.UniqueName("sim2real-pvar-b-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = second, Path = "/", Tags = Mark });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = second }));
        var secondArn = (await iam.GetUserAsync(new GetUserRequest { UserName = second })).User.Arn;

        // ONE document, no wildcard, no user name in it -- only the variable. Region is absent from an
        // iam ARN by construction; the account comes from an ARN the target itself minted.
        JsonNode? document = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "SelfServiceOnly",
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("iam:ListAccessKeys", "iam:ListUserTags"),
                ["Resource"] = $"arn:aws:iam::{account}:user/{Variable}",
            }),
        };
        var policy = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-pvar-shared-"),
            PolicyDocument = Dumps(document),
            Description = $"sim2real {Check}",
            Tags = Mark,
        })).Policy;
        var policyArn = policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }));

        // --- The variable is STORED, not resolved at write time. Read back through a different
        // operation than the one that wrote it.
        var stored = await DefaultVersionDocument(iam, policyArn);
        JsonNode? storedResource = stored!["Statement"]![0]!["Resource"];
        Ensure(
            Py.Equal(storedResource, $"arn:aws:iam::{account}:user/{Variable}"),
            $"the stored default policy version must still contain the literal variable {Py.Repr(Variable)} -- expansion belongs to evaluation time, not to CreatePolicy; expected 'arn:aws:iam::{account}:user/{Variable}', GetPolicyVersion returned {Py.Repr(storedResource)}");
        Ensure(
            !Dumps(stored).Contains(first, StringComparison.Ordinal) && !Dumps(stored).Contains(second, StringComparison.Ordinal),
            $"neither user name may appear in the stored document -- if it does, the target resolved the variable at write time and cannot be serving two callers from one policy; the document is {Py.Repr(stored)}");

        var signer = new Dictionary<string, AmazonIdentityManagementServiceClient>();

        foreach (var name in new[] { first, second })
        {
            await iam.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = name, PolicyArn = policyArn });
            ctx.OnCleanup(() => iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = name, PolicyArn = policyArn }));
            var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = name })).AccessKey;
            ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = name, AccessKeyId = key.AccessKeyId }));
            signer[name] = ctx.IamClient(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));
        }

        // --- Both users hold the SAME policy ARN. Asserted before any conclusion is drawn from an
        // authorization outcome, so an unattached policy can never read as a working variable.
        foreach (var name in new[] { first, second })
        {
            var attached = new List<string>();
            await foreach (var page in iam.Paginators.ListAttachedUserPolicies(new ListAttachedUserPoliciesRequest { UserName = name }).Responses)
            {
                foreach (var p in (page.AttachedPolicies ?? []))
                {
                    attached.Add(p.PolicyArn);
                }
            }

            Ensure(
                attached.SequenceEqual([policyArn]),
                $"{Py.Repr(name)} must hold exactly the one shared policy and nothing else, or a success below could come from a different grant; expected [{Py.Repr(policyArn)}], the paginated ListAttachedUserPolicies reports {Py.Repr(attached)}");

            var inline = new List<string>();
            await foreach (var page in iam.Paginators.ListUserPolicies(new ListUserPoliciesRequest { UserName = name }).Responses)
            {
                foreach (var n in (page.PolicyNames ?? []))
                {
                    inline.Add(n);
                }
            }

            Ensure(
                inline.Count == 0,
                $"{Py.Repr(name)} must hold no inline policy at this point, so the shared managed policy is the only possible source of a grant; ListUserPolicies reports {Py.Repr(inline)}");
        }

        // --- Twin positive controls, one per caller: the same document expands differently for each.
        foreach (var name in new[] { first, second })
        {
            var selfRead = await Poll(
                () => Outcome(() => signer[name].ListAccessKeysAsync(new ListAccessKeysRequest { UserName = name })),
                o => o == "OK",
                BudgetS(ctx, 90.0),
                intervalS: 3,
                description: $"the shared policy's {Variable} expands to {Py.Repr(name)} and permits its own read");
            Ensure(
                selfRead == "OK",
                $"{Variable} must expand to {Py.Repr(name)}, so that user's real signed ListAccessKeys on ITSELF must succeed; expected 'OK', got {Py.Repr(selfRead)} -- an emulator that string-compares the ARN literally denies this");
        }

        // --- The negatives, in the same instant, symmetric. Nothing changed between these and the
        // successes above except which name the request addresses.
        var cross = new Dictionary<(string, string), (string, string)>
        {
            [(first, second)] = await Rejected(() => signer[first].ListAccessKeysAsync(new ListAccessKeysRequest { UserName = second })),
            [(second, first)] = await Rejected(() => signer[second].ListAccessKeysAsync(new ListAccessKeysRequest { UserName = first })),
        };
        var callerArns = new Dictionary<string, string> { [first] = firstArn, [second] = secondArn };

        string NoAllow(string caller, string target)
        {
            return $"User: {callerArns[caller]} is not authorized to perform: iam:ListAccessKeys on resource: user {target} because no identity-based policy allows the iam:ListAccessKeys action";
        }

        string expected = "";
        foreach (var ((caller, target), (code, message)) in (cross.Select(x => (x.Key, x.Value))))
        {
            Ensure(
                code == "AccessDenied",
                $"{Variable} expands to {Py.Repr(caller)}, so the shared policy grants nothing on {Py.Repr(target)} and the real signed call must be refused with exactly AccessDenied; got {Py.Repr(code)} -- an emulator that treats the variable as a wildcard over-permits here, and the symmetry of the two refusals rules out 'this one user happens to be denied everything'");
            expected = WithAuthorizationDetails(NoAllow(caller, target), message);
            Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
        }

        // --- Restore: an EXPLICIT cross-user grant makes the refused call work, proving the refusal was
        // the variable's scoping and not a blanket ban on reading another user.
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = first,
            PolicyName = Escalation,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:ListAccessKeys", ["Resource"] = secondArn }),
            }),
        });
        ctx.OnCleanup(() => DropUserPolicy(iam, first, Escalation));
        var widened = await Poll(
            () => Outcome(() => signer[first].ListAccessKeysAsync(new ListAccessKeysRequest { UserName = second })),
            o => o == "OK",
            BudgetS(ctx, 90.0),
            intervalS: 3,
            description: "an explicit cross-user grant makes the previously refused read succeed");
        Ensure(
            widened == "OK",
            $"with {Py.Repr(secondArn)} named explicitly in an inline policy, {Py.Repr(first)}'s real signed call must succeed -- so the earlier AccessDenied was the variable's scoping, not a refusal of cross-user reads in general; expected 'OK', got {Py.Repr(widened)}");

        // --- And removing it puts the boundary back.
        await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = first, PolicyName = Escalation });
        var (narrowedCode, narrowedMessage) = await Poll(
            () => OutcomeAndMessage(() => signer[first].ListAccessKeysAsync(new ListAccessKeysRequest { UserName = second })),
            o => o.Item1 == "AccessDenied",
            BudgetS(ctx, 90.0),
            intervalS: 3,
            description: "removing the explicit grant restores the variable-scoped refusal");
        Ensure(
            narrowedCode == "AccessDenied",
            $"once the explicit grant is deleted, only the {Variable} policy remains and the cross-user read must be refused with exactly AccessDenied again; got {Py.Repr(narrowedCode)}");
        expected = WithAuthorizationDetails(NoAllow(first, second), narrowedMessage!);
        Ensure(narrowedMessage == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(narrowedMessage)}");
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
    /// `"OK"` on success, else the AWS error code; callers poll it or assert an exact value.
    /// </summary>
    private static async Task<string> Outcome(Func<Task> fn)
    {
        try
        {
            await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc.ErrorCode ?? "NO_ERROR_CODE";
        }

        return "OK";
    }

    /// <summary>
    /// `("OK", None)` on success, else the AWS error `(code, message)`.
    /// </summary>
    private static async Task<(string, string?)> OutcomeAndMessage(Func<Task> fn)
    {
        try
        {
            await fn();
        }
        catch (AmazonServiceException exc)
        {
            var err = exc;
            return (err.ErrorCode ?? "NO_ERROR_CODE", err.Message);
        }

        return ("OK", null);
    }

    /// <summary>
    /// `(code, message)` of a call real AWS MUST refuse; an unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Rejected<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS refuses this call, but it SUCCEEDED and returned {Py.Repr(result)}");

    /// <summary>
    /// IAM's access-denied text: `base` followed by a pointer to the per-request authorization id, the one
    /// opaque token read back from the message; the console link names us-east-1.
    /// </summary>
    private static string WithAuthorizationDetails(string baseValue, string message)
    {
        var region = "us-east-1";
        var marker = "authorization id: ";
        var authId = !string.IsNullOrEmpty(message) && message.Contains(marker, StringComparison.Ordinal) ? Py.RSplit(message, marker, 1)[^1] : "<absent>";
        return $"{Py.Str(baseValue)}. Go to https://{region}.console.aws.amazon.com/iam/home?region={region}#/authorization-details/{authId} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {authId}";
    }

    /// <summary>
    /// Bounded retry with a deadline; raises on timeout. New keys and attachments propagate asynchronously
    /// and no API reports them effective.
    /// </summary>
    private static async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS, string description)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var last = await probe();

        while (!predicate(last))
        {
            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"{description} did not happen within {timeoutS}s; last observation {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            last = await probe();
        }

        return last;
    }

    /// <summary>
    /// The default version's document as a dict, via GetPolicy + GetPolicyVersion. The extra unquote is
    /// idempotent if botocore already URL-decoded the document.
    /// </summary>
    private static async Task<JsonNode?> DefaultVersionDocument(AmazonIdentityManagementServiceClient iam, string policyArn)
    {
        var defaultValue = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = policyArn })).Policy.DefaultVersionId;
        JsonNode? doc = Document((await iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = policyArn, VersionId = defaultValue })).PolicyVersion.Document);

        if (Py.IsString(doc))
        {
            return JsonNode.Parse(Uri.UnescapeDataString(doc!.GetValue<string>()));
        }

        return doc;
    }

    /// <summary>
    /// Teardown-only: tolerate the inline policy already being deleted by the body.
    /// </summary>
    private static async Task DropUserPolicy(AmazonIdentityManagementServiceClient iam, string user, string policyName)
    {
        try
        {
            await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = policyName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }
}
