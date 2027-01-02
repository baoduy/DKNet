// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// Author: DRUNK Coding Team
// File: BlobProviderStreamingSaveArchitectureTests.cs
// Description: Every shipped blob provider overrides the streaming SaveAsync instead of inheriting the buffering default.

using System.Reflection;
using DKNet.Svc.BlobStorage.AwsS3;
using DKNet.Svc.BlobStorage.AzureStorage;
using DKNet.Svc.BlobStorage.Local;

namespace Svc.BlobStorage.Tests.Architecture;

/// <summary>
///     <see cref="BlobService.SaveAsync(BlobDetails.BlobStreamData, CancellationToken)" />'s base implementation buffers
///     the whole upload into <see cref="BinaryData" /> before <see cref="BlobService" /> checks the size limit, so a
///     provider that inherits it reads an oversized or hostile upload fully into memory before rejecting it. Every
///     provider shipped today overrides it with a genuinely streaming write behind the size-limited stream.
///     <para>
///         Tier-1 rule (architecture review DRK-2914): the three providers pass today and this locks that in for the
///         next provider added to these packages.
///     </para>
/// </summary>
public sealed class BlobProviderStreamingSaveArchitectureTests
{
    #region Fields

    private static readonly Assembly[] ProviderAssemblies =
    [
        typeof(LocalBlobService).Assembly,
        typeof(S3BlobService).Assembly,
        typeof(AzureStorageBlobService).Assembly
    ];

    #endregion

    #region Methods

    private static List<Type> ConcreteProviders() =>
        ProviderAssemblies
            .SelectMany(a => a.GetTypes())
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(BlobService).IsAssignableFrom(t))
            .ToList();

    [Fact]
    public void ConcreteProviders_AreDiscovered_SoTheRuleCannotPassVacuously() =>
        ConcreteProviders().ShouldBe(
            [typeof(LocalBlobService), typeof(S3BlobService), typeof(AzureStorageBlobService)],
            ignoreOrder: true,
            "the provider assemblies' concrete BlobService types; if a provider was added or renamed, extend this list " +
            "so the streaming-save rule below keeps covering every provider");

    [Fact]
    public void ConcreteProviders_StreamingSaveAsync_IsOverriddenNotInheritedFromBlobService()
    {
        var offenders = ConcreteProviders()
            .Where(t => t.GetMethod(
                    nameof(BlobService.SaveAsync),
                    BindingFlags.Public | BindingFlags.Instance,
                    [typeof(BlobDetails.BlobStreamData), typeof(CancellationToken)])!
                .DeclaringType == typeof(BlobService))
            .Select(t => t.FullName)
            .ToList();

        offenders.ShouldBeEmpty(
            "BlobService's default SaveAsync(BlobStreamData) buffers the entire stream into memory before the size " +
            "limit is checked, so a provider that inherits it lets one large or hostile upload exhaust memory. " +
            "Override it with a streaming write that reads through ValidateFile(BlobStreamData)'s size-limited " +
            "stream, as LocalBlobService, S3BlobService and AzureStorageBlobService do. Offenders: " +
            string.Join(", ", offenders));
    }

    #endregion
}
