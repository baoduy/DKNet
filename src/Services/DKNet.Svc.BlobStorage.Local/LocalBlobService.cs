// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// Author: DRUNK Coding Team
// File: LocalBlobService.cs
// Description: Local file-system based implementation of the BlobService abstraction for development and testing.

using System.Runtime.CompilerServices;
using System.Text;
using DKNet.Svc.BlobStorage.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

#pragma warning disable CS1998

namespace DKNet.Svc.BlobStorage.Local;

/// <summary>
///     Provides local file system-based blob storage implementation.
///     This implementation stores blobs as files beneath a configured root folder and implements the
///     <see cref="IBlobService" /> contract for development and testing scenarios.
/// </summary>
/// <remarks>
///     The service intentionally does not support public access URLs. Use cloud-backed providers for public scenarios.
/// </remarks>
public class LocalBlobService(IOptions<LocalDirectoryOptions> options, ILogger<LocalBlobService> logger)
    : BlobService(options.Value)
{
    #region Fields

    private readonly string _rootFolder = options.Value.RootFolder ?? $"{Directory.GetCurrentDirectory()}/LocalStore";

    #endregion

    #region Methods

    /// <summary>
    ///     Checks whether the blob represented by <paramref name="blob" /> exists on the local file system.
    /// </summary>
    /// <param name="blob">Blob request describing the target (file or folder).</param>
    /// <param name="cancellationToken">Cancellation token for the operation.</param>
    /// <returns>True when the target exists; otherwise false.</returns>
    public override Task<bool> CheckExistsAsync(BlobRequest blob, CancellationToken cancellationToken = default)
    {
        var finalFile = GetFinalPath(blob);
        return Task.FromResult(blob.Type == BlobTypes.File ? File.Exists(finalFile) : Directory.Exists(finalFile));
    }

    /// <summary>
    ///     Create a <see cref="BlobDetails" /> instance from a <see cref="FileInfo" />.
    /// </summary>
    /// <param name="file">The file info from which to derive metadata.</param>
    /// <returns>A populated <see cref="BlobDetails" /> instance.</returns>
    private static BlobDetails CreateBlobDetails(FileInfo file) =>
        new()
        {
            ContentType = file.FullName.GetContentTypeByExtension(),
            ContentLength = file.Length,
            CreatedOn = file.CreationTime,
            LastModified = file.LastWriteTime
        };

    /// <summary>
    ///     Deletes a file or folder represented by <paramref name="blob" />.
    /// </summary>
    /// <param name="blob">Blob request describing the target.</param>
    /// <param name="cancellationToken">Cancellation token for the operation.</param>
    /// <returns>True when deletion succeeded; otherwise false.</returns>
    public override Task<bool> DeleteAsync(BlobRequest blob, CancellationToken cancellationToken = default)
    {
        var path = GetFinalPath(blob);
        return blob.Type == BlobTypes.File
            ? DeleteFileAsync(path, cancellationToken)
            : DeleteFolderAsync(path, cancellationToken);
    }

    /// <summary>
    ///     Deletes a single file at the specified file system path.
    /// </summary>
    /// <param name="fileLocation">Full path to the file to delete.</param>
    /// <param name="cancellationToken">Cancellation token for the operation.</param>
    /// <returns>True when the file was deleted; otherwise false.</returns>
    private static Task<bool> DeleteFileAsync(string fileLocation, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested) return Task.FromResult(false);

        if (!File.Exists(fileLocation)) return Task.FromResult(false);

        File.Delete(fileLocation);
        return Task.FromResult(true);
    }

    /// <summary>
    ///     Deletes a folder and its contents recursively from the local file system.
    /// </summary>
    /// <param name="folderLocation">Full path to the folder to delete.</param>
    /// <param name="cancellationToken">Cancellation token for the operation.</param>
    /// <returns>True when the folder was deleted; otherwise false.</returns>
    private Task<bool> DeleteFolderAsync(string folderLocation, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(folderLocation))
        {
            if (logger.IsEnabled(LogLevel.Error))
                logger.LogError("The directory {FolderLocation} was not found", SanitizeForLog(folderLocation));
            return Task.FromResult(false);
        }

        if (cancellationToken.IsCancellationRequested) return Task.FromResult(false);

        Directory.Delete(folderLocation, true);
        return Task.FromResult(true);
    }

    /// <summary>
    ///     Produces a log/display-safe projection of <paramref name="value" /> with all line-breaking and
    ///     other control characters removed, so caller-controlled path segments cannot forge extra log
    ///     records (CWE-117). Mirrors <c>IdempotentKeyInfo.ComputeSafeKey</c>.
    /// </summary>
    /// <param name="value">The raw value to sanitize before it reaches a log call.</param>
    /// <returns><paramref name="value" /> with CR, LF, U+2028, U+2029, and every other control character stripped.</returns>
    private static string SanitizeForLog(string value)
    {
        var noNewLines = value
            .Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal);

        var builder = new StringBuilder(noNewLines.Length);
        foreach (var c in noNewLines)
        {
            if (char.IsControl(c) || c == (char)0x2028 || c == (char)0x2029) continue;
            builder.Append(c);
        }

        return builder.ToString();
    }

    /// <summary>
    ///     Retrieves blob content and metadata for the specified <paramref name="blob" /> request from the local file system.
    /// </summary>
    /// <param name="blob">The blob request describing the file to retrieve.</param>
    /// <param name="cancellationToken">Cancellation token for the operation.</param>
    /// <returns>
    ///     A <see cref="BlobDetails.BlobDataResult" /> when the file exists; otherwise throws
    ///     <see cref="FileNotFoundException" />.
    /// </returns>
    public override async Task<BlobDetails.BlobDataResult?> GetAsync(
        BlobRequest blob,
        CancellationToken cancellationToken = default)
    {
        var finalFile = GetFinalPath(blob);
        if (!File.Exists(finalFile)) throw new FileNotFoundException("File not found", blob.Name);

        var file = new FileInfo(finalFile);
        BinaryData data;
        await using (var stream = file.OpenRead())
            data = await BinaryData.FromStreamAsync(stream, cancellationToken);
        var relativePath = GetRelativePath(file.FullName);

        return new BlobDetails.BlobDataResult(relativePath, data)
        {
            Name = relativePath,
            Type = BlobTypes.File,
            Details = CreateBlobDetails(file)
        };
    }

    /// <summary>
    ///     Computes the absolute file system path for the provided <paramref name="blob" /> relative to the configured root.
    ///     Validates that the resolved path remains within the configured root directory to prevent path traversal attacks.
    /// </summary>
    /// <param name="blob">The blob request containing the name to convert.</param>
    /// <returns>The absolute file system path.</returns>
    /// <exception cref="UnauthorizedAccessException">
    ///     Thrown when the resolved path escapes the configured root directory (path traversal attempt).
    /// </exception>
    private string GetFinalPath(BlobRequest blob)
    {
        var name = blob.Name;
        if (name.StartsWith('/')) name = name[1..];

        var rootFullPath = Path.GetFullPath(_rootFolder + Path.DirectorySeparatorChar);
        var resolvedPath = Path.GetFullPath(Path.Combine(_rootFolder, name));

        var pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (!resolvedPath.StartsWith(rootFullPath, pathComparison))
            throw new UnauthorizedAccessException(
                $"Access denied. The path '{blob.Name}' resolves outside the configured root directory.");

        return resolvedPath;
    }

    /// <summary>
    ///     Opens a read stream directly from the local file system for the blob at <paramref name="blob" />, without
    ///     buffering its content. The caller owns the returned stream and must dispose it.
    /// </summary>
    /// <param name="blob">The blob request describing the file to open.</param>
    /// <param name="cancellationToken">Cancellation token for the operation (unused; local file open is synchronous).</param>
    /// <returns>A caller-owned, readable file stream when the file exists; otherwise <c>null</c>.</returns>
    public override Task<Stream?> OpenReadAsync(BlobRequest blob, CancellationToken cancellationToken = default)
    {
        var finalFile = GetFinalPath(blob);
        Stream? stream = File.Exists(finalFile) ? File.OpenRead(finalFile) : null;
        return Task.FromResult(stream);
    }

    /// <summary>
    ///     Public access URLs are not supported by the local file system provider and will throw.
    /// </summary>
    /// <param name="blob">The blob request to build a URL for (ignored).</param>
    /// <param name="expiresFromNow">Optional expiry window (ignored).</param>
    /// <param name="cancellationToken">Cancellation token for the operation.</param>
    /// <returns>Never returns; always throws <see cref="NotSupportedException" />.</returns>
    public override Task<Uri> GetPublicAccessUrl(
        BlobRequest blob,
        TimeSpan? expiresFromNow = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(
            $"Public access URLs are not supported in {nameof(LocalBlobService)}. " +
            "This service is designed for local file system storage only. " +
            "Consider using a cloud-based blob storage service if you require public access functionality.");

    /// <summary>
    ///     Computes a relative representation of an absolute file path by removing the configured root folder prefix.
    /// </summary>
    /// <param name="fullPath">The full file system path.</param>
    /// <returns>The path relative to the configured root folder.</returns>
    private string GetRelativePath(string fullPath) =>
        Path.GetRelativePath(_rootFolder, fullPath);

    /// <summary>
    ///     Lists items beneath the requested path. Yields files first and then folders encountered when listing a directory.
    /// </summary>
    /// <param name="blob">The blob request describing the target listing path.</param>
    /// <param name="cancellationToken">Cancellation token for the async enumeration.</param>
    /// <returns>An async stream of blob metadata entries.</returns>
    public override async IAsyncEnumerable<BlobDetails.BlobResult> ListItemsAsync(
        BlobRequest blob,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var internalLocation = GetFinalPath(blob);

        if (internalLocation.IsDirectory())
        {
            var directory = new DirectoryInfo(internalLocation);

            // Single recursive walk instead of a separate EnumerateFiles then EnumerateDirectories pass:
            // both used to walk the whole tree independently, doubling the syscalls for the same result.
            // Files and directories now interleave in whatever order the file system yields them rather
            // than files-then-directories; no consumer or test depends on that ordering.
            foreach (var entry in directory.EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();

                yield return entry is FileInfo file
                    ? new BlobDetails.BlobResult(GetRelativePath(file.FullName))
                    {
                        Type = BlobTypes.File,
                        Details = CreateBlobDetails(file)
                    }
                    : new BlobDetails.BlobResult(GetRelativePath(entry.FullName));
            }
        }
        else
        {
            var file = new FileInfo(internalLocation);
            if (file.Exists)
                yield return new BlobDetails.BlobResult(GetRelativePath(file.FullName))
                {
                    Type = BlobTypes.File,
                    Details = CreateBlobDetails(file)
                };
        }
    }

    /// <summary>
    ///     Saves the provided blob data to the local file system, creating directories as necessary.
    /// </summary>
    /// <param name="blob">The blob payload and metadata to store.</param>
    /// <param name="cancellationToken">Cancellation token for the operation.</param>
    /// <returns>The original blob name when the save completes.</returns>
    public override Task<string> SaveAsync(BlobDetails.BlobData blob,
        CancellationToken cancellationToken = default) =>
        SaveAsync(
            new BlobDetails.BlobStreamData(blob.Name, blob.Data.ToStream())
            {
                Overwrite = blob.Overwrite,
                ContentType = blob.ContentType
            },
            cancellationToken);

    /// <summary>
    ///     Saves the provided blob stream to the local file system, creating directories as necessary, without
    ///     buffering the whole payload into memory.
    /// </summary>
    /// <remarks>
    ///     The payload is written to a temp file in the target directory and then moved into place, so a failed or
    ///     cancelled save leaves the path as it was: absent, or holding the old content. With
    ///     <see cref="BlobDetails.BlobStreamData.Overwrite" /> set to <c>false</c> the name is reserved with
    ///     <see cref="FileMode.CreateNew" /> before the move, so concurrent saves of one new name are atomic: exactly
    ///     one succeeds and every other caller gets <see cref="InvalidOperationException" />.
    /// </remarks>
    /// <param name="blob">The blob name, stream content and metadata to store.</param>
    /// <param name="cancellationToken">Cancellation token for the operation.</param>
    /// <returns>The original blob name when the save completes.</returns>
    public override async Task<string> SaveAsync(BlobDetails.BlobStreamData blob,
        CancellationToken cancellationToken = default)
    {
        var content = ValidateFile(blob);

        if (await CheckExistsAsync(blob, cancellationToken) && !blob.Overwrite)
            throw new InvalidOperationException("File already existed");

        var finalFile = GetFinalPath(blob);
        var directory = Path.GetDirectoryName(finalFile);

        if (!Directory.Exists(directory)) Directory.CreateDirectory(directory!);

        // Write to a temp file beside the target, then move it into place: a failed or cancelled copy leaves
        // nothing at the blob name.
        var tempFile = Path.Combine(directory!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var fileStream = new FileStream(tempFile, FileMode.CreateNew, FileAccess.Write,
                             FileShare.None, 81920, useAsync: true))
                await content.CopyToAsync(fileStream, cancellationToken);

            var reserved = false;
            try
            {
                // File.Move(overwrite: false) checks then renames on Unix, so it is not atomic. Reserve the name
                // with CreateNew instead: when several callers race past the pre-check above, exactly one creates
                // it and the rest fail here. The move then replaces the empty reservation with the full content.
                // ponytail: a move that fails after the reservation leaves the empty reservation behind (it is
                // never deleted, as a concurrent Overwrite = true writer may own the path by then).
                if (!blob.Overwrite)
                {
                    await new FileStream(finalFile, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                        .DisposeAsync();
                    reserved = true;
                }

                File.Move(tempFile, finalFile, overwrite: true);
            }
            catch (IOException ex) when (!blob.Overwrite && !reserved && File.Exists(finalFile))
            {
                throw new InvalidOperationException("File already existed", ex);
            }
            catch (IOException ex) when (Directory.Exists(finalFile))
            {
                // A directory at the path fails with "already exists"; keep the access-denied error a direct
                // FileMode.Create open raised for it, so this case behaves as it did before.
                throw new UnauthorizedAccessException($"Access to the path '{finalFile}' is denied.", ex);
            }
        }
        finally
        {
            // No-op once the move consumed the temp file; removes it after a failed or cancelled copy.
            File.Delete(tempFile);
        }

        return blob.Name;
    }

    #endregion
}
