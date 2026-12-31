// Translated from behavioral/s3/check_select_object_content_permission_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.select-object-content-permission-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class SelectObjectContentPermissionDenied
{
    /// <summary>
    /// A caller without s3:GetObject is denied SelectObjectContent with AccessDenied and its exact message
    /// and gets no records; once granted s3:GetObject, the same call fails only with the exact
    /// MethodNotAllowed of the withdrawn API, still without records.
    /// </summary>
    [Test]
    [DisplayName("s3.select-object-content-permission-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var s3 = ctx.S3;
        var bucket = await CreateBucket(ctx);
        var key = "secret.jsonl";
        var body = "{\"a\": 1}\n{\"a\": 2}\n{\"a\": 3}\n"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) });
        ctx.OnCleanup(() => s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key }));

        // Positive control, decoupled from SelectObjectContent entirely: the object and the owner's
        // credentials are otherwise healthy for S3.
        var fetched = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(
            Py.Equal(fetched, body),
            $"positive control: a plain GetObject on the same object must return the bytes written; got {Py.Repr(fetched)}");

        var userName = FidelityContext.UniqueName("sim2real-s3select-user-");
        var userArn = (await iam.CreateUserAsync(new CreateUserRequest { UserName = userName })).User.Arn;
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var policyName = "no-get-object";
        // Grants an unrelated permission but NOT s3:GetObject on the
        // target bucket/object -- IAM's default-deny means
        // SelectObjectContent (which requires s3:GetObject) is denied.
        var policyDoc = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" }),
        });
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = userName, PolicyName = policyName, PolicyDocument = policyDoc });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = policyName }));

        var accessKey = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var accessKeyId = accessKey.AccessKeyId;
        var secretAccessKey = accessKey.SecretAccessKey;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = accessKeyId }));

        await WaitForIamCredentials(ctx, accessKeyId, secretAccessKey);
        var restrictedS3 = ctx.S3Client(credentials: new BasicAWSCredentials(accessKeyId, secretAccessKey));

        // (code, message, got_records) for one refused SelectObjectContent attempt. Raises AssertionError when the call
        // succeeds, saying whether any Records came back.
        async Task<(string, string, bool)> Select(AmazonS3Client client)
        {
            SelectObjectContentResponse resp = default!;
            try
            {
                resp = await client.SelectObjectContentAsync(new SelectObjectContentRequest
                {
                    BucketName = bucket,
                    Key = key,
                    Expression = "SELECT * FROM S3Object s",
                    ExpressionType = "SQL",
                    InputSerialization = new InputSerialization { JSON = new JSONInput { JsonType = JsonType.Lines } },
                    OutputSerialization = new OutputSerialization { JSON = new JSONOutput() },
                });
            }
            catch (AmazonServiceException exc)
            {
                var error = exc;
                return (error.ErrorCode, error.Message, false);
            }

            var got = resp.Payload.Any(eventValue => eventValue is RecordsEvent);
            throw Fail($"SelectObjectContent was expected to be refused and it succeeded (records: {Py.Repr(got)})");
        }

        var (code, message, gotRecords) = await Select(restrictedS3);
        Ensure(
            code == "AccessDenied",
            $"a caller whose identity policy grants no s3:GetObject must be refused SelectObjectContent with AccessDenied; got code={Py.Repr(code)} got_records={Py.Repr(gotRecords)}");
        var wantMessage = $"User: {userArn} is not authorized to perform: s3:GetObject on resource: \"arn:aws:s3:::{bucket}/{key}\" because no identity-based policy allows the s3:GetObject action";
        Ensure(message == wantMessage, $"the AccessDenied message is {Py.Repr(message)}, want {Py.Repr(wantMessage)}");
        Ensure(!gotRecords, "the denied caller must never receive any Records data");
        // The denial happens on the initial call itself (a plain 403 ClientError, not a
        // partially-consumed event stream), so no Records data was ever produced for the
        // unauthorized caller -- `_select` returns got_records=False on every ClientError path.

        // Restore: grant the SAME restricted user s3:GetObject on this object and replay the
        // IDENTICAL call. S3 Select is closed to new accounts, so no caller gets a successful Select
        // response; the permitted caller's verdict must change from AccessDenied to that fixed refusal,
        // proving the AccessDenied came from IAM.
        var objectArn = $"arn:aws:s3:::{bucket}/{key}";
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = userName,
            PolicyName = policyName,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" },
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = objectArn }),
            }),
        });

        var deadline = FidelityTime.Monotonic() + 60.0;
        var (restoredCode, restoredMessage, restoredRecords) = await Select(restrictedS3);

        while (restoredCode == "AccessDenied")
        {
            if (FidelityTime.Monotonic() >= deadline)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
            (restoredCode, restoredMessage, restoredRecords) = await Select(restrictedS3);
        }

        Ensure(
            restoredCode != "AccessDenied",
            $"granting s3:GetObject to the SAME restricted user must change the identical SelectObjectContent call's verdict away from AccessDenied within 60s; still {Py.Repr(restoredCode)}");
        Ensure(
            restoredCode == "MethodNotAllowed",
            $"once permitted, this account's fixed answer for SelectObjectContent must be exactly MethodNotAllowed (AWS discontinued S3 Select for accounts created after 2024-07-25), not a different code; got {Py.Repr(restoredCode)} message={Py.Repr(restoredMessage)}");
        Ensure(
            restoredMessage == "The specified method is not allowed against this resource.",
            $"MethodNotAllowed's message is {Py.Repr(restoredMessage)}, want 'The specified method is not allowed against this resource.'");
        Ensure(!restoredRecords, "the now-permitted caller must still never receive Records data");
    }

    private static async Task<string> CreateBucket(FidelityContext ctx)
    {
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-s3select-");
        var kwargs = new PutBucketRequest { BucketName = bucket };

        if (ctx.Region != "us-east-1")
        {
            kwargs.BucketRegionName = ctx.Region;
        }

        await s3.PutBucketAsync(kwargs);
        ctx.OnCleanup(() => s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket }));
        return bucket;
    }

    /// <summary>
    /// Poll with the new access key until IAM eventual-consistency clears.
    /// </summary>
    private static async Task WaitForIamCredentials(FidelityContext ctx, string accessKeyId, string secretAccessKey, double timeoutS = 60.0, double intervalS = 2.0)
    {
        var sts = ctx.StsClient(credentials: new BasicAWSCredentials(accessKeyId, secretAccessKey));
        var deadline = FidelityTime.Monotonic() + timeoutS;
        Exception? lastExc = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                return;
            }
            catch (Exception exc)
            {
                lastExc = exc;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"IAM credentials never became usable within {timeoutS}s: {lastExc?.Message}");
    }
}
