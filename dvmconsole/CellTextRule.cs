// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2026 DVMProject Authors
*
*/

using System.Globalization;
using System.Windows.Controls;
using System.Windows.Data;

namespace dvmconsole;

/// <summary>
/// A table row that can tell whether what was typed in one of its cells is valid.
/// </summary>
internal interface ITextChecked
{
    /// <param name="property">The property the cell shows.</param>
    /// <param name="text">What was typed.</param>
    /// <returns>What is wrong with the text, or null.</returns>
    string CheckText(string property, string text);
}

/// <summary>
/// Asks the row about the text typed in a cell, before the cell's edit can end. An exception from the property comes too
/// late for that: the table ends the edit, still shows the text, and the row keeps its old value.
/// </summary>
public sealed class CellTextRule : ValidationRule
{
    /// <inheritdoc />
    public override ValidationResult Validate(object value, CultureInfo cultureInfo, BindingExpressionBase owner)
    {
        return owner is BindingExpression { DataItem: ITextChecked row } binding &&
               row.CheckText(binding.ParentBinding.Path.Path, value as string) is string wrong
            ? new ValidationResult(false, wrong)
            : ValidationResult.ValidResult;
    }

    /// <inheritdoc />
    public override ValidationResult Validate(object value, CultureInfo cultureInfo) => ValidationResult.ValidResult;
}
