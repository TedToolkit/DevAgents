// -----------------------------------------------------------------------
// <copyright file="ChatDictationService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.Versioning;
using System.Speech.Recognition;

using DevAgents.Application.Contracts.Services;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Desktop;

[Singleton<IChatDictationService>]
public sealed class ChatDictationService : IChatDictationService
{
    public Task<string> DictateAsync(Task stop, IProgress<int> audioLevel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stop);
        return Task.Run(() => OperatingSystem.IsWindows()
            ? RecognizeAsync(stop, audioLevel, cancellationToken)
            : throw new PlatformNotSupportedException("Dictation requires Windows speech recognition."), cancellationToken);
    }

    [SupportedOSPlatform("windows")]
    private static async Task<string> RecognizeAsync(Task stop, IProgress<int> audioLevel, CancellationToken cancellationToken)
    {
        using var engine = new SpeechRecognitionEngine();
        engine.LoadGrammar(new DictationGrammar());
        cancellationToken.ThrowIfCancellationRequested();
        engine.SetInputToDefaultAudioDevice();
        var transcript = new List<string>();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.AudioLevelUpdated += (_, args) => audioLevel.Report(args.AudioLevel);
        engine.SpeechRecognized += (_, args) => transcript.Add(args.Result.Text);
        engine.RecognizeCompleted += (_, args) =>
        {
            if (args.Error is { } error)
            {
                finished.TrySetException(error);
            }
            else
            {
                finished.TrySetResult();
            }
        };
        cancellationToken.ThrowIfCancellationRequested();
        engine.RecognizeAsync(RecognizeMode.Multiple);
        try
        {
            if (await Task.WhenAny(finished.Task, stop).WaitAsync(cancellationToken).ConfigureAwait(false) == stop)
            {
                engine.RecognizeAsyncStop();
            }

            await finished.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
            return string.Join(" ", transcript);
        }
        finally
        {
            if (!finished.Task.IsCompleted)
            {
                engine.RecognizeAsyncCancel();
            }
        }
    }
}