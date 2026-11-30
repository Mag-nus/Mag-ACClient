using System;
using System.Collections.Generic;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client.Protocol;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// The order the retail client takes waiting messages in, which is the order of the fragments in its packets.
    /// The expected orders are the ones retail captures show for messages queued together.
    /// </summary>
    [TestClass]
    public class SendQueueTests
    {
        [TestMethod]
        [DataRow(1, "1")]
        [DataRow(2, "1 2")]
        [DataRow(3, "1 3 2")]
        [DataRow(4, "1 4 3 2")]
        [DataRow(7, "1 7 6 5 4 3 2")]
        public void MessagesOfOnePriority_LeaveFirstThenNewestFirst(int count, string expected)
        {
            var queue = new SendQueue<int>();
            for (var i = 1; i <= count; i++)
                queue.Insert(5, i);

            Assert.AreEqual(expected, string.Join(" ", Drain(queue)));
            Assert.AreEqual(0, queue.Count);
        }

        [TestMethod]
        public void MessagesQueuedWhileOthersWait_FollowTheSameRule()
        {
            var queue = new SendQueue<int>();
            queue.Insert(5, 1);
            queue.Insert(5, 2);
            queue.Insert(5, 3);

            Assert.IsTrue(queue.TryRemoveMin(out var first));
            Assert.AreEqual(1, first);

            // 3 is now at the top, with 2 behind it.
            queue.Insert(5, 4);
            Assert.AreEqual("3 4 2", string.Join(" ", Drain(queue)));
        }

        [TestMethod]
        public void ALowerPriorityNumber_LeavesFirst()
        {
            var queue = new SendQueue<string>();
            queue.Insert(5, "a");
            queue.Insert(5, "b");
            queue.Insert(1, "urgent");
            queue.Insert(9, "late");
            queue.Insert(5, "c");

            var order = Drain(queue);
            Assert.AreEqual("urgent", order[0]);
            Assert.AreEqual("late", order[4]);
        }

        [TestMethod]
        public void TheQueueGrows()
        {
            var queue = new SendQueue<int>();
            for (var i = 0; i < 1000; i++)
                queue.Insert((uint)(1000 - i), i);

            var order = Drain(queue);
            Assert.AreEqual(1000, order.Count);
            for (var i = 0; i < 1000; i++)
                Assert.AreEqual(999 - i, order[i]);

            Assert.IsFalse(queue.TryRemoveMin(out _));
        }

        private static List<T> Drain<T>(SendQueue<T> queue)
        {
            var order = new List<T>();
            while (queue.TryRemoveMin(out var item))
                order.Add(item);

            return order;
        }
    }
}
