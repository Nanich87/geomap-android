using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace GeoMap.Core.Gnss
{
    /// <summary>How the receiver answered one setup step.</summary>
    public enum SetupOutcome
    {
        /// <summary>The receiver acknowledged the command.</summary>
        Ok,

        /// <summary>The receiver refused it (UBX-ACK-NAK or a Unicore error).</summary>
        Refused,

        /// <summary>No answer within the timeout, after every attempt.</summary>
        NoAnswer,
    }

    /// <summary>
    /// The answer to one setup step; <see cref="UsedFallback"/> when its fallback was sent after a refusal.
    /// </summary>
    public sealed record SetupResult(SetupStep Step, SetupOutcome Outcome, bool UsedFallback = false);

    /// <summary>
    /// Sends setup steps one at a time over a running <see cref="GnssReceiver"/> and waits for each acknowledgement:
    /// UBX-ACK-ACK/NAK (u-blox) or "$command,…,response: OK" (Unicore). The receiver keeps reading meanwhile, so
    /// NMEA and NTRIP go on.
    /// </summary>
    public sealed class ReceiverConfigurator(GnssReceiver receiver)
    {
        /// <summary>How long to wait for each answer.</summary>
        public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(2);

        /// <summary>How many times a step is sent when there is no answer.</summary>
        public int Attempts { get; init; } = 2;

        /// <summary>"$command,GPGGA 0.2,response: OK*4F" (also "response: PARSING FAILD …").</summary>
        public static bool IsUnicoreResponse(string line, string command, out bool ok)
        {
            ok = false;
            if (!line.StartsWith("$command,", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var rest = line["$command,".Length..];
            var comma = rest.LastIndexOf(",response:", StringComparison.OrdinalIgnoreCase);
            if (comma < 0 || !string.Equals(rest[..comma].Trim(), command, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            ok = rest[(comma + ",response:".Length)..].TrimStart().StartsWith("OK", StringComparison.OrdinalIgnoreCase);
            return true;
        }

        /// <summary>
        /// Sends the steps in order and returns how each was answered; <paramref name="progress"/> gets the step being
        /// sent.
        /// </summary>
        public async Task<List<SetupResult>> RunAsync(IReadOnlyList<SetupStep> steps, IProgress<string>? progress = null,
            CancellationToken ct = default)
        {
            var results = new List<SetupResult>();
            for (var i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                progress?.Report($"{i + 1}/{steps.Count}: {step.Description}");
                var outcome = await SendAsync(step, ct).ConfigureAwait(false);
                if (outcome == SetupOutcome.Refused && step.Fallback is { } fallback)
                {
                    progress?.Report($"{i + 1}/{steps.Count}: {fallback.Description}");
                    results.Add(new SetupResult(fallback, await SendAsync(fallback, ct).ConfigureAwait(false), UsedFallback: true));
                }
                else
                {
                    results.Add(new SetupResult(step, outcome));
                }
            }

            return results;
        }

        /// <summary>Sends one step and waits for its acknowledgement, trying again when there is none.</summary>
        private async Task<SetupOutcome> SendAsync(SetupStep step, CancellationToken ct)
        {
            for (var attempt = 0; attempt < Attempts; attempt++)
            {
                var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var acks = new UbxAckParser();

                void OnData(object? _, byte[] data)
                {
                    if (step.Ack is not SetupAck.Ubx ubx)
                    {
                        return;
                    }

                    foreach (var (cls, id, ok) in acks.Push(data))
                    {
                        if (cls == ubx.Class && id == ubx.Id)
                        {
                            answer.TrySetResult(ok);
                        }
                    }
                }

                void OnLine(object? _, string line)
                {
                    if (step.Ack is SetupAck.UnicoreText t && IsUnicoreResponse(line, t.Command, out var ok))
                    {
                        answer.TrySetResult(ok);
                    }
                }

                receiver.DataReceived += OnData;
                receiver.SentenceReceived += OnLine;
                try
                {
                    await receiver.WriteAsync(step.Data, ct).ConfigureAwait(false);
                    var done = await Task.WhenAny(answer.Task, Task.Delay(Timeout, ct)).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    if (done == answer.Task)
                    {
                        return answer.Task.Result ? SetupOutcome.Ok : SetupOutcome.Refused;
                    }
                }
                finally
                {
                    receiver.DataReceived -= OnData;
                    receiver.SentenceReceived -= OnLine;
                }
            }

            return SetupOutcome.NoAnswer;
        }
    }
}
