//
//  Copyright (c) Microsoft Corporation. All rights reserved.
//  Licensed under the MIT License. See License.txt in the project root for license information.
//
using System.ComponentModel.Composition;
using System.Windows.Input;
using Microsoft.VisualStudio.Utilities;

namespace Microsoft.VisualStudio.Text.Editor
{
    /// <summary>
    /// Determines what modifier key to use for go to definition by mouse click + modifier keypress.
    /// </summary>
    [Export(typeof(EditorOptionDefinition))]
    [Name(DefaultWpfViewOptions.ClickGoToDefModifierKeyName)]
    public sealed class ClickGotoDefModifierKeyOption : WpfViewOptionDefinition<ModifierKeys>
    {
        /// <summary>
        /// Gets the default value.
        /// </summary>
        public override ModifierKeys Default => ModifierKeys.Control;

        /// <summary>
        /// Gets the key for the option.
        /// </summary>
        public override EditorOptionKey<ModifierKeys> Key => DefaultWpfViewOptions.ClickGoToDefModifierKeyId;
    }
}
