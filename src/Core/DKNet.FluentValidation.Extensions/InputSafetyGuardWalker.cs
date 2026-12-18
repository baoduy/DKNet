// <copyright file="InputSafetyGuardWalker.cs" company="https://drunkcoding.net">
// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using FluentValidation;
using FluentValidation.Results;

namespace DKNet.FluentValidation.Extensions;

/// <summary>
///     Walks a request object and checks every string in it: public readable instance properties, nested objects,
///     list and array elements, dictionary keys and values. Skips null, value types and exempt members.
/// </summary>
internal static class InputSafetyGuardWalker
{
    /// <summary>The deepest level that is still checked; the request object is level 1 (R2).</summary>
    internal const int MaxDepth = 16;

    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> Properties = new();

    /// <summary>Returns the guard failures of <paramref name="request" />, in walk order.</summary>
    internal static List<ValidationFailure> Walk(object request, bool checkSqlPatterns)
    {
        var walker = new Walker(checkSqlPatterns);
        walker.Container(request, string.Empty, 1);
        return walker.Failures;
    }

    private static PropertyInfo[] PropertiesOf(Type type) =>
        Properties.GetOrAdd(type, static t => t
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead
                        && p.GetMethod is { IsPublic: true }
                        && p.GetIndexParameters().Length == 0
                        && !Attribute.IsDefined(p, typeof(InputSafetyExemptAttribute), true))
            .ToArray());

    private sealed class Walker(bool checkSqlPatterns)
    {
        public List<ValidationFailure> Failures { get; } = [];

        /// <summary>Checks an object, list, array or dictionary at <paramref name="level" />.</summary>
        public void Container(object container, string path, int level)
        {
            if (level > MaxDepth)
            {
                // One failure at the container; nothing below it is walked (also stops reference cycles).
                Fail(path, InputSafetyErrorCodes.TooDeep);
                return;
            }

            var next = level + 1;
            var index = 0;
            switch (container)
            {
                case IDictionary dictionary:
                    foreach (DictionaryEntry entry in dictionary)
                    {
                        // The key text never enters the path (R1).
                        Visit(entry.Key, Index(path, index) + ".Key", next);
                        Visit(entry.Value, Index(path, index) + ".Value", next);
                        index++;
                    }

                    break;
                case IEnumerable items:
                    foreach (var item in items)
                        Visit(item, Index(path, index++), next);
                    break;
                default:
                    var type = container.GetType();
                    foreach (var property in PropertiesOf(type))
                    {
                        var name = ValidatorOptions.Global.PropertyNameResolver(type, property, null);
                        Visit(property.GetValue(container), path.Length == 0 ? name : $"{path}.{name}", next);
                    }

                    break;
            }
        }

        private static string Index(string path, int index) =>
            string.Create(CultureInfo.InvariantCulture, $"{path}[{index}]");

        private void Visit(object? value, string path, int level)
        {
            switch (value)
            {
                case null or ValueType:
                    return;
                case string text:
                    Check(text, path);
                    return;
                default:
                    Container(value, path, level);
                    return;
            }
        }

        private void Check(string text, string path)
        {
            if (InputSafetyDetectors.HasScriptMarkup(text, InputSafetyDetectors.DefaultTimeout))
                Fail(path, InputSafetyErrorCodes.ScriptMarkup);
            if (checkSqlPatterns && InputSafetyDetectors.HasSqlPattern(text, InputSafetyDetectors.DefaultTimeout))
                Fail(path, InputSafetyErrorCodes.SqlPattern);
        }

        private void Fail(string path, string errorCode) =>
            Failures.Add(new ValidationFailure(path, InputSafetyDetectors.Messages[errorCode]) { ErrorCode = errorCode });
    }
}
