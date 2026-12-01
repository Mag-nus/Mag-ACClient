using System;

namespace Mag_ACClient.Core.Scripting
{
    /// <summary>
    /// Where a <see cref="Script"/> is.
    /// </summary>
    public enum ScriptStatus
    {
        /// <summary>
        /// It hasn't been started.
        /// </summary>
        NotStarted,

        /// <summary>
        /// It is running, or has reached its end and is waiting for the events it asked to be told of.
        /// </summary>
        Running,

        /// <summary>
        /// It reached its end with nothing left to wait for, or logged its character out.
        /// </summary>
        Finished,

        /// <summary>
        /// It couldn't be read, or stopped on an error. <see cref="Script.Error"/> says which.
        /// </summary>
        Failed,

        /// <summary>
        /// It was stopped from outside.
        /// </summary>
        Stopped,
    }
}
