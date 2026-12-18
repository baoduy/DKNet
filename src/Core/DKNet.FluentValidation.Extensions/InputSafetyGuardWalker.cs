// <copyright file="InputSafetyGuardWalker.cs" company="https://drunkcoding.net">
// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentValidation;
using FluentValidation.Results;

namespace DKNet.FluentValidation.Extensions;

/// <summary>
///     Walks a request object and checks every string in it: public readable instance properties, nested objects,
///     list and array elements, dictionary keys and values, <see cref="Uri" /> values, and JSON values
///     (<see cref="JsonNode" />, <see cref="JsonElement" />) walked as JSON. Skips null, other value types and
///     exempt members. Each object is walked once, so the walk is bounded by the payload size.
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
        // Containers already walked, and those on the current path. A shared reference is walked once, so the
        // walk stays bounded by the payload size; a reference on the current path is a cycle, unrolled until R2
        // stops it.
        private readonly HashSet<object> _walked = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<object> _onPath = new(ReferenceEqualityComparer.Instance);
        private bool _stopped;

        public List<ValidationFailure> Failures { get; } = [];

        /// <summary>Checks an object, list, array or dictionary at <paramref name="level" />.</summary>
        public void Container(object container, string path, int level)
        {
            if (!Enter(path, level) || (!_walked.Add(container) && !_onPath.Contains(container)))
                return;

            var added = _onPath.Add(container);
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

            if (added)
                _onPath.Remove(container);
        }

        private static string Index(string path, int index) =>
            string.Create(CultureInfo.InvariantCulture, $"{path}[{index}]");

        /// <summary>
        ///     R2: a container past <see cref="MaxDepth" /> gets ONE too-deep failure and ends the walk, so a cycle
        ///     with fan-out is not unrolled once per branch.
        /// </summary>
        private bool Enter(string path, int level)
        {
            if (_stopped)
                return false;
            if (level <= MaxDepth)
                return true;

            Fail(path, InputSafetyErrorCodes.TooDeep);
            _stopped = true;
            return false;
        }

        private void Visit(object? value, string path, int level)
        {
            switch (value)
            {
                case null:
                    return;
                case string text:
                    Check(text, path);
                    return;
                case Uri uri:
                    // A string leaf: Uri getters such as AbsolutePath throw on a relative Uri.
                    Check(uri.OriginalString, path);
                    return;
                case JsonElement element:
                    Json(element, path, level);
                    return;
                case ValueType:
                    return;
                case JsonNode node:
                    // Walked as JSON, never through Parent or Root.
                    Json(node, path, level);
                    return;
                default:
                    Container(value, path, level);
                    return;
            }
        }

        private void Json(JsonNode node, string path, int level)
        {
            if (node is JsonValue value)
            {
                if (value.TryGetValue<string>(out var text))
                    Check(text, path);
                return;
            }

            if (!Enter(path, level))
                return;

            var index = 0;
            if (node is JsonObject jsonObject)
            {
                foreach (var (key, item) in jsonObject)
                {
                    Check(key, Index(path, index) + ".Key");
                    Visit(item, Index(path, index) + ".Value", level + 1);
                    index++;
                }

                return;
            }

            foreach (var item in node.AsArray())
                Visit(item, Index(path, index++), level + 1);
        }

        private void Json(JsonElement element, string path, int level)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.String:
                    Check(element.GetString()!, path);
                    return;
                case JsonValueKind.Object when Enter(path, level):
                    var index = 0;
                    foreach (var property in element.EnumerateObject())
                    {
                        Check(property.Name, Index(path, index) + ".Key");
                        Json(property.Value, Index(path, index) + ".Value", level + 1);
                        index++;
                    }

                    return;
                case JsonValueKind.Array when Enter(path, level):
                    var position = 0;
                    foreach (var item in element.EnumerateArray())
                        Json(item, Index(path, position++), level + 1);
                    return;
            }
        }

        private void Check(string text, string path)
        {
            if (_stopped)
                return;
            if (InputSafetyDetectors.HasScriptMarkup(text, InputSafetyDetectors.DefaultTimeout))
                Fail(path, InputSafetyErrorCodes.ScriptMarkup);
            if (checkSqlPatterns && InputSafetyDetectors.HasSqlPattern(text, InputSafetyDetectors.DefaultTimeout))
                Fail(path, InputSafetyErrorCodes.SqlPattern);
        }

        private void Fail(string path, string errorCode) =>
            Failures.Add(new ValidationFailure(path, InputSafetyDetectors.Messages[errorCode]) { ErrorCode = errorCode });
    }
}
