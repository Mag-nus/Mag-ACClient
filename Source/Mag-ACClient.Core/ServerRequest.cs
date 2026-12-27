using System;
using System.Threading.Tasks;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Something asked of the server that it answers with a line of text, with one of its numbered errors, or by sending what has changed.
    /// </summary>
    internal sealed class ServerRequest
    {
        private readonly TaskCompletionSource<UseResult> answer = new TaskCompletionSource<UseResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Whether a line of the server's says that it is done. Null for a request that isn't answered so.
        /// </summary>
        public Func<string, bool> Succeeds { get; init; }

        /// <summary>
        /// Whether what has changed comes after the line that says it is done. The request ends with that.
        /// </summary>
        public bool IsFollowedByUpdate { get; init; }

        /// <summary>
        /// Whether a line of the server's says why it isn't done.
        /// </summary>
        public Func<string, bool> Fails { get; init; }

        /// <summary>
        /// Whether what the server has sent is as it was asked to be.
        /// </summary>
        public Func<bool> IsDone { get; init; }

        /// <summary>
        /// The line that said it is done, or null.
        /// </summary>
        public string Text { get; private set; }

        public Task<UseResult> Answer => answer.Task;

        public void Finish(UseResult result)
        {
            answer.TrySetResult(result);
        }

        public void Cancel()
        {
            answer.TrySetCanceled();
        }

        /// <summary>
        /// Ends the request if the server has just sent what it asked for.
        /// </summary>
        public void Check()
        {
            if (Text != null || (IsDone != null && IsDone()))
                answer.TrySetResult(UseResult.Done);
        }

        /// <summary>
        /// Takes a line, and returns whether it was the answer.
        /// </summary>
        public bool TakeLine(string line)
        {
            if (Succeeds != null && Succeeds(line))
            {
                Text = line;
                return IsFollowedByUpdate || answer.TrySetResult(UseResult.Done);
            }

            return Fails != null && Fails(line) && answer.TrySetResult(UseResult.Refused(line));
        }
    }
}
