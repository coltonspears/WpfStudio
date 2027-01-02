using Newtonsoft.Json.Linq;

namespace WpfStudio.LanguageServers.Sessions;

/// <summary>
/// What servers are told that WpfStudio can do.
/// </summary>
internal static class ClientAbilities
{
    private const string Text =
        """
        {
          "general": { "positionEncodings": ["utf-16"] },
          "window": { "showMessage": { "messageActionItem": { "additionalPropertiesSupport": false } } },
          "workspace": {
            "applyEdit": true,
            "workspaceEdit": { "documentChanges": true },
            "didChangeConfiguration": { "dynamicRegistration": false },
            "didChangeWatchedFiles": { "dynamicRegistration": false },
            "executeCommand": { "dynamicRegistration": false },
            "configuration": true,
            "workspaceFolders": true
          },
          "textDocument": {
            "synchronization": { "didSave": true },
            "completion": {
              "contextSupport": true,
              "completionItem": {
                "snippetSupport": false,
                "commitCharactersSupport": true,
                "documentationFormat": ["markdown", "plaintext"],
                "preselectSupport": true,
                "insertReplaceSupport": true,
                "labelDetailsSupport": true,
                "resolveSupport": { "properties": ["documentation", "detail", "additionalTextEdits"] }
              }
            },
            "hover": { "contentFormat": ["markdown", "plaintext"] },
            "signatureHelp": {
              "signatureInformation": {
                "documentationFormat": ["plaintext", "markdown"],
                "parameterInformation": { "labelOffsetSupport": true },
                "activeParameterSupport": true
              }
            },
            "definition": { "linkSupport": true },
            "references": {},
            "formatting": {},
            "rangeFormatting": {},
            "rename": {},
            "foldingRange": { "foldingRange": { "collapsedText": true } },
            "codeAction": {
              "codeActionLiteralSupport": {
                "codeActionKind": { "valueSet": ["quickfix", "refactor", "refactor.extract", "refactor.inline", "refactor.rewrite", "source", "source.organizeImports"] }
              },
              "disabledSupport": true,
              "dataSupport": true,
              "resolveSupport": { "properties": ["edit", "command"] }
            },
            "publishDiagnostics": { "codeDescriptionSupport": true }
          }
        }
        """;

    /// <summary>
    /// The list in the protocol's form.
    /// </summary>
    public static JObject All => JObject.Parse(Text);
}
