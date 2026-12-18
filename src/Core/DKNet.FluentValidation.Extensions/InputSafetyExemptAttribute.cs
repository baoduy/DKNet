// <copyright file="InputSafetyExemptAttribute.cs" company="https://drunkcoding.net">
// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

namespace DKNet.FluentValidation.Extensions;

/// <summary>
///     Marks a property the input-safety guard skips, together with everything under it.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class InputSafetyExemptAttribute : Attribute;
