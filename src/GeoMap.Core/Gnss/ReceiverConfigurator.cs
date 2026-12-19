namespace GeoMap.Core.Gnss
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Sends setup steps one at a time over a running <see cref="GnssReceiver"/> and waits for each acknowledgement:
    /// UBX-ACK-ACK/NAK (u-blox) or "$command,…,response: OK" (Unicore). The receiver keeps reading meanwhile, so
    /// NMEA and NTRIP go on.
    /// </summary>
    /// <param name="receiver">The running receiver.</param>
    public sealed class ReceiverConfigurator(GnssReceiver receiver)
    {
        /// <summary>How long to wait for each answer.</summary>
        public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(2);

        /// <summary>How many times a step is sent when there is no answer.</summary>
        public int Attempts { get; init; } = 2;

        /// <summary>"$command,GPGGA 0.2,response: OK*4F" (also "response: PARSING FAILD …").</summary>
        /// <param name="line">A line received.</param>
        /// <param name="command">The command sent.</param>
        /// <param name="ok">Whether the answer is OK.</param>
        /// <returns>True when the line answers this command.</returns>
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
        /// <param name="steps">The steps to send.</param>
        /// <param name="progress">Gets each step's description as it starts.</param>
        /// <param name="ct">Stops the setup.</param>
        /// <returns>The answer to each step.</returns>
        public async Task<List<SetupResult>> RunAsync(
            IReadOnlyList<SetupStep> steps,
            IProgress<string>? progress = null,
            CancellationToken ct = default)
        {
            var results = new List<SetupResult>();
            for (var i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                progress?.Report($"{i + 1}/{steps.Count}: {step.Description}");
                var outcome = await SendAsync(step, ct).ConfigureAwait(false);
                if (outcome == SetupOutcome.Refused && step.Fallback is SetupStep fallback)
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
        /// <param name="step">The step.</param>
        /// <param name="ct">Stops the waiting.</param>
        /// <returns>Accepted, refused or no answer.</returns>
        private async Task<SetupOutcome> SendAsync(SetupStep step, CancellationToken ct)
        {
            for (var attempt = 0; attempt < Attempts; attempt++)
            {
                var waiter = new AckWaiter(step);
                receiver.DataReceived += waiter.OnData;
                receiver.SentenceReceived += waiter.OnLine;
                try
                {
                    await receiver.WriteAsync(step.Data, ct).ConfigureAwait(false);
                    var done = await Task.WhenAny(waiter.Answer, Task.Delay(Timeout, ct)).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    if (done == waiter.Answer)
                    {
                        return waiter.Answer.Result ? SetupOutcome.Ok : SetupOutcome.Refused;
                    }
                }
                finally
                {
                    receiver.DataReceived -= waiter.OnData;
                    receiver.SentenceReceived -= waiter.OnLine;
                }
            }

            return SetupOutcome.NoAnswer;
        }

        /// <summary>Waits for the receiver's answer to one step: a UBX ACK/NAK or a Unicore response line.</summary>
        /// <param name="step">The step whose answer is awaited.</param>
        private sealed class AckWaiter(SetupStep step)
        {
            private readonly TaskCompletionSource<bool> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly UbxAckParser acks = new();

            /// <summary>Completes with true for an acknowledgement and false for a refusal.</summary>
            public Task<bool> Answer => answer.Task;

            /// <summary>Looks for the UBX ACK or NAK of the step in raw receiver data.</summary>
            /// <param name="sender">The receiver.</param>
            /// <param name="data">The bytes received.</param>
            public void OnData(object? sender, byte[] data)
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

            /// <summary>Looks for the Unicore response to the step's command in a received line.</summary>
            /// <param name="sender">The receiver.</param>
            /// <param name="line">The line received.</param>
            public void OnLine(object? sender, string line)
            {
                if (step.Ack is SetupAck.UnicoreText t && IsUnicoreResponse(line, t.Command, out var ok))
                {
                    answer.TrySetResult(ok);
                }
            }
        }
    }
}
