using System.Globalization;
using System.Text.RegularExpressions;
using InMemoryAws.Sns.Model;

namespace InMemoryAws;

/// <summary>
/// SMS: the account's SMS attributes, opted-out numbers and the SMS sandbox. The cloud keeps them and
/// answers for them as SNS does, but sends no SMS: a new account is in the sandbox and has no
/// origination numbers, and a sandbox number's one-time password is never revealed.
/// </summary>
internal sealed partial class InternalSnsClient
{
    private static readonly HashSet<string> SmsAttributeNames = new(StringComparer.Ordinal)
    {
        "MonthlySpendLimit", "DeliveryStatusIAMRole", "DeliveryStatusSuccessSamplingRate", "DefaultSenderID",
        "DefaultSMSType", "UsageReportS3Bucket",
    };

    /// <summary>What SNS accepts as a phone number to check or opt in: digits, optionally after a <c>+</c>.</summary>
    private static readonly Regex PhoneNumber = new(@"^\+?[0-9]{1,15}$", RegexOptions.CultureInvariant);

    /// <summary>An E.164 number, as Publish, an <c>sms</c> subscription and the SMS sandbox (Pinpoint SMS) require.</summary>
    internal static readonly Regex E164 = new(@"^\+[0-9]{2,15}$", RegexOptions.CultureInvariant);

    private const int MaxSandboxPage = 100;

    public GetSMSAttributesResponse GetSMSAttributes(GetSMSAttributesRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("GetSMSAttributes", AnyResource);

        var requested = request.Attributes ?? [];
        if (requested.FirstOrDefault(name => !SmsAttributeNames.Contains(name)) is { } unknown)
        {
            throw new InternalInvalidParameterException($"Unknown attribute requested: {unknown}");
        }

        var sms = _resources.Sms;
        Dictionary<string, string> attributes;
        lock (sms.Gate)
        {
            attributes = sms.Attributes
                .Where(a => requested.Count == 0 || requested.Contains(a.Key))
                .ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal);
        }

        _cloud.RecordOperation(AwsServiceName.Sns, "GetSMSAttributes");
        return new GetSMSAttributesResponse { Attributes = attributes }.SetCommonProperties();
    }

    public SetSMSAttributesResponse SetSMSAttributes(SetSMSAttributesRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("SetSMSAttributes", AnyResource);

        var requested = request.Attributes ?? [];
        foreach (var (name, value) in requested)
        {
            if (!SmsAttributeNames.Contains(name))
            {
                throw new InternalInvalidParameterException($"{name} is not a valid attribute");
            }

            if (name == "DefaultSMSType" && !string.IsNullOrEmpty(value) && value is not ("Promotional" or "Transactional"))
            {
                throw new InternalInvalidParameterException("DefaultSMSType is invalid");
            }
        }

        var sms = _resources.Sms;
        lock (sms.Gate)
        {
            foreach (var (name, value) in requested)
            {
                // An empty value removes the attribute.
                if (string.IsNullOrEmpty(value))
                {
                    sms.Attributes.Remove(name);
                }
                else
                {
                    sms.Attributes[name] = value;
                }
            }
        }

        _cloud.RecordOperation(AwsServiceName.Sns, "SetSMSAttributes");
        return new SetSMSAttributesResponse().SetCommonProperties();
    }

    public CheckIfPhoneNumberIsOptedOutResponse CheckIfPhoneNumberIsOptedOut(CheckIfPhoneNumberIsOptedOutRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("CheckIfPhoneNumberIsOptedOut", AnyResource);

        var number = ValidPhoneNumber(request.PhoneNumber);
        var sms = _resources.Sms;
        bool optedOut;
        lock (sms.Gate)
        {
            optedOut = sms.OptedOut.Contains(number);
        }

        _cloud.RecordOperation(AwsServiceName.Sns, "CheckIfPhoneNumberIsOptedOut");
        return new CheckIfPhoneNumberIsOptedOutResponse { IsOptedOut = optedOut }.SetCommonProperties();
    }

    public OptInPhoneNumberResponse OptInPhoneNumber(OptInPhoneNumberRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("OptInPhoneNumber", AnyResource);

        var number = ValidPhoneNumber(request.PhoneNumber);
        var sms = _resources.Sms;
        lock (sms.Gate)
        {
            sms.OptedOut.Remove(number);
        }

        _cloud.RecordOperation(AwsServiceName.Sns, "OptInPhoneNumber");
        return new OptInPhoneNumberResponse().SetCommonProperties();
    }

    public ListPhoneNumbersOptedOutResponse ListPhoneNumbersOptedOut(ListPhoneNumbersOptedOutRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("ListPhoneNumbersOptedOut", AnyResource);

        var sms = _resources.Sms;
        List<string> numbers;
        string? nextToken;
        lock (sms.Gate)
        {
            (numbers, nextToken) = SnsPagination.Page(sms.OptedOut.ToList(), request.NextToken);
        }

        _cloud.RecordOperation(AwsServiceName.Sns, "ListPhoneNumbersOptedOut");
        return new ListPhoneNumbersOptedOutResponse { PhoneNumbers = numbers, NextToken = nextToken }.SetCommonProperties();
    }

    public GetSMSSandboxAccountStatusResponse GetSMSSandboxAccountStatus(GetSMSSandboxAccountStatusRequest request)
    {
        Require("GetSMSSandboxAccountStatus", AnyResource);

        _cloud.RecordOperation(AwsServiceName.Sns, "GetSMSSandboxAccountStatus");
        return new GetSMSSandboxAccountStatusResponse { IsInSandbox = true }.SetCommonProperties();
    }

    public ListOriginationNumbersResponse ListOriginationNumbers(ListOriginationNumbersRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("ListOriginationNumbers", AnyResource);

        ValidateMaxResults(request.MaxResults, 30);

        // AWS End User Messaging serves this listing, and it refuses an empty token rather than
        // reading it as the first page.
        if (request.NextToken is { Length: 0 })
        {
            throw new AwsServiceException("Invalid parameter: NextToken") { ErrorCode = "ValidationException" };
        }

        _cloud.RecordOperation(AwsServiceName.Sns, "ListOriginationNumbers");
        return new ListOriginationNumbersResponse { PhoneNumbers = [] }.SetCommonProperties();
    }

    public CreateSMSSandboxPhoneNumberResponse CreateSMSSandboxPhoneNumber(CreateSMSSandboxPhoneNumberRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("CreateSMSSandboxPhoneNumber", AnyResource);

        // SNS relays the SMS service's refusal, request id and all.
        var number = request.PhoneNumber ?? string.Empty;
        if (!E164.IsMatch(number))
        {
            throw new InternalInvalidParameterException(
                "Invalid parameter: Validation Error Occurred - Reason=\"INVALID_PARAMETER\" Fields=\"destinationPhoneNumber\" " +
                $"(Service: PinpointSmsVoiceV2, Status Code: 400, Request ID: {Guid.NewGuid():D})");
        }

        if (number.StartsWith("+0", StringComparison.Ordinal))
        {
            throw new InternalInvalidParameterException(
                "Invalid parameter: The following parameter is null, empty or invalid: ['destinationPhoneNumber'] " +
                $"(Service: PinpointSmsVoiceV2, Status Code: 400, Request ID: {Guid.NewGuid():D})");
        }

        var sms = _resources.Sms;
        lock (sms.Gate)
        {
            if (!sms.Sandbox.ContainsKey(number))
            {
                // Six digits, never with a leading zero.
                var password = (100_000 + RandomNumber(900_000)).ToString(CultureInfo.InvariantCulture);
                sms.Sandbox[number] = new SnsSmsAccount.SandboxNumber(password);
            }
        }

        _cloud.RecordOperation(AwsServiceName.Sns, "CreateSMSSandboxPhoneNumber");
        return new CreateSMSSandboxPhoneNumberResponse().SetCommonProperties();
    }

    public VerifySMSSandboxPhoneNumberResponse VerifySMSSandboxPhoneNumber(VerifySMSSandboxPhoneNumberRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("VerifySMSSandboxPhoneNumber", AnyResource);

        var sms = _resources.Sms;
        lock (sms.Gate)
        {
            if (request.PhoneNumber is null || !sms.Sandbox.TryGetValue(request.PhoneNumber, out var entry))
            {
                throw SandboxNumberNotFound();
            }

            if (entry.Status != "Verified")
            {
                if (!string.Equals(entry.OneTimePassword, request.OneTimePassword, StringComparison.Ordinal))
                {
                    throw new AwsServiceException("Verification code has expired, cannot verify the destination phone number.")
                    {
                        ErrorCode = "VerificationException"
                    };
                }

                entry.Status = "Verified";
            }
        }

        _cloud.RecordOperation(AwsServiceName.Sns, "VerifySMSSandboxPhoneNumber");
        return new VerifySMSSandboxPhoneNumberResponse().SetCommonProperties();
    }

    public DeleteSMSSandboxPhoneNumberResponse DeleteSMSSandboxPhoneNumber(DeleteSMSSandboxPhoneNumberRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("DeleteSMSSandboxPhoneNumber", AnyResource);

        var sms = _resources.Sms;
        lock (sms.Gate)
        {
            if (request.PhoneNumber is null || !sms.Sandbox.Remove(request.PhoneNumber))
            {
                throw SandboxNumberNotFound();
            }
        }

        _cloud.RecordOperation(AwsServiceName.Sns, "DeleteSMSSandboxPhoneNumber");
        return new DeleteSMSSandboxPhoneNumberResponse().SetCommonProperties();
    }

    public ListSMSSandboxPhoneNumbersResponse ListSMSSandboxPhoneNumbers(ListSMSSandboxPhoneNumbersRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("ListSMSSandboxPhoneNumbers", AnyResource);

        ValidateMaxResults(request.MaxResults, MaxSandboxPage);

        // AWS End User Messaging serves this listing, and it refuses an empty token rather than
        // reading it as the first page.
        if (request.NextToken is { Length: 0 })
        {
            throw new InternalInvalidParameterException("Invalid parameter: The following parameters are null, empty or invalid: ['nextToken']");
        }

        var sms = _resources.Sms;
        List<SMSSandboxPhoneNumber> numbers;
        string? nextToken;
        lock (sms.Gate)
        {
            (var page, nextToken) = SnsPagination.Page(sms.Sandbox.Keys.ToList(), request.NextToken, request.MaxResults ?? MaxSandboxPage);
            numbers = page.Select(n => new SMSSandboxPhoneNumber { PhoneNumber = n, Status = sms.Sandbox[n].Status }).ToList();
        }

        _cloud.RecordOperation(AwsServiceName.Sns, "ListSMSSandboxPhoneNumbers");
        return new ListSMSSandboxPhoneNumbersResponse { PhoneNumbers = numbers, NextToken = nextToken }.SetCommonProperties();
    }

    /// <summary><paramref name="phoneNumber"/>, or SNS's refusal of a value that isn't a phone number.</summary>
    private static string ValidPhoneNumber(string? phoneNumber) =>
        phoneNumber is not null && PhoneNumber.IsMatch(phoneNumber)
            ? phoneNumber
            : throw new InternalInvalidParameterException("Invalid parameter: PhoneNumber Reason: input incorrectly formatted");

    /// <summary>Refuses a <c>MaxResults</c> outside 1 to <paramref name="maximum"/>, as SNS's request validation words it.</summary>
    private static void ValidateMaxResults(int? maxResults, int maximum)
    {
        var constraint = maxResults switch
        {
            > 0 when maxResults > maximum => $"Member must have value less than or equal to {maximum}",
            < 1 => "Member must have value greater than or equal to 1",
            _ => null,
        };
        if (constraint is not null)
        {
            throw new AwsServiceException(
                $"1 validation error detected: Value '{maxResults}' at 'maxResults' failed to satisfy constraint: {constraint}")
            {
                ErrorCode = "ValidationError"
            };
        }
    }

    private static AwsServiceException SandboxNumberNotFound() =>
        new("Resource does not exist")
        {
            ErrorCode = "ResourceNotFound",
            StatusCode = System.Net.HttpStatusCode.NotFound
        };

    private static int RandomNumber(int exclusiveMaximum)
    {
#if NETSTANDARD2_0
        var bytes = Guid.NewGuid().ToByteArray();
        return (int)(BitConverter.ToUInt32(bytes, 0) % (uint)exclusiveMaximum);
#else
        return System.Security.Cryptography.RandomNumberGenerator.GetInt32(exclusiveMaximum);
#endif
    }
}
