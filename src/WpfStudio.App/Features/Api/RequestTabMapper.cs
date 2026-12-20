using System.IO;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Testing;

namespace WpfStudio.App.Features.Api;

/// <summary>Pure mapping, URL/parameter synchronization, and JSON check helpers for <see cref="ApiRequestTabViewModel"/>.</summary>
internal static class RequestTabMapper
{
    public static ApiRequest ToModel(ApiRequestTabViewModel tab, string address) => new()
    {
        Id = tab.SavedRequestId ?? ApiRequest.NewId(),
        Name = tab.Name.Trim().Length > 0 ? tab.Name.Trim() : "Untitled request",
        Method = tab.Method.Trim().ToUpperInvariant(),
        Url = address,
        Query = tab.Query.ToModels(),
        PathParameters = tab.PathParameters.ToModels(),
        Headers = tab.Headers.ToModels(),
        BodyMode = tab.BodyEditor.BodyMode,
        Body = tab.BodyEditor.Body,
        Form = tab.BodyEditor.Form.ToModels(),
        BodyFilePath = tab.BodyEditor.BodyFilePath,
        GraphQLVariables = tab.BodyEditor.GraphQLVariables,
        GraphQLOperation = tab.BodyEditor.GraphQLOperation,
        Auth = tab.Auth.ToModel(),
        Proxy = tab.Proxy.ToModel(),
        Settings = tab.Settings.ToModel(),
        Description = tab.Settings.Description,
        RequestSchema = tab.RequestSchema,
        ResponseSchema = tab.ResponseSchema,
        Tests = tab.Checks.ToTests(),
        Captures = tab.Checks.ToCaptures(),
        Messages = tab.Stream.MessagesModel(),
        Code = tab.Code,
        Grpc = tab.BodyEditor.Grpc.ToModel(),
    };

    public static string ApplyRequest(
        ApiRequestTabViewModel tab,
        ApiRequest request,
        string? collectionId,
        string? savedRequestId)
    {
        tab.CollectionId = collectionId;
        tab.SavedRequestId = savedRequestId;
        tab.Name = request.Name;
        tab.Method = request.Method;
        tab.RequestSchema = request.RequestSchema;
        tab.ResponseSchema = request.ResponseSchema;
        tab.Query.Load(request.Query);
        tab.PathParameters.Load(request.PathParameters);
        tab.Headers.Load(request.Headers);
        tab.Auth.Load(request.Auth);
        tab.Checks.Load(request.Tests, request.Captures);
        tab.Proxy.Load(request.Proxy);
        tab.BodyEditor.Load(request);
        tab.Settings.Load(request);
        tab.Code = request.Code;
        tab.Stream.LoadMessages(request.Messages);
        tab.Section = request.BodyMode != BodyMode.None && request.Query.Count == 0
            ? ApiRequestTabViewModel.BodySection
            : ApiRequestTabViewModel.ParamsSection;
        return request.Url;
    }

    public static (string Address, IEnumerable<KeyValue> Query, List<KeyValue> PathParameters) SyncAddress(
        string urlText,
        IReadOnlyList<KeyValue> existingQuery,
        IReadOnlyList<KeyValue> existingPathParameters)
    {
        var (address, typed) = RequestUrl.Split(urlText);
        var disabled = new List<KeyValue>();
        var descriptions = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var old in existingQuery)
        {
            if (!old.Enabled)
            {
                disabled.Add(old);
            }
            else
            {
                descriptions.TryAdd(old.Key, old.Description);
            }
        }

        foreach (var row in typed)
        {
            row.Description = descriptions.GetValueOrDefault(row.Key, "");
        }

        var pathParameters = RequestUrl.SynchronizePathParameters(address, existingPathParameters);
        return (address, typed.Concat(disabled), pathParameters);
    }

    public static ResponseTest BuildTestForJson(JsonTreeNode node)
    {
        if (node.IsContainer)
        {
            return new ResponseTest
            {
                Subject = TestSubject.JsonValue,
                Target = node.Path,
                Operator = TestOperator.HasType,
                Expected = node.Type,
            };
        }

        if (node.Value is { } value)
        {
            return new ResponseTest
            {
                Subject = TestSubject.JsonValue,
                Target = node.Path,
                Operator = TestOperator.Equals,
                Expected = value,
            };
        }

        return new ResponseTest
        {
            Subject = TestSubject.JsonValue,
            Target = node.Path,
            Operator = TestOperator.Exists,
        };
    }

    public static string SuggestCaptureVariable(JsonTreeNode node)
    {
        var suggested = node.Name.TrimStart('[').TrimEnd(']').Trim();
        if (suggested.Length == 0 || suggested == "$" || char.IsDigit(suggested[0]))
        {
            return "value";
        }

        return suggested;
    }

    public static string FormatCodeToolTip(CodeLink? code) => code is null
        ? ""
        : $"Go to the {code.Kind.ToLowerInvariant()} this request was made from: {Path.GetFileName(code.FilePath)}, line {code.Line}";
}
