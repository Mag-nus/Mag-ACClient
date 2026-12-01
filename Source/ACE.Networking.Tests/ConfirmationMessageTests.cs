using System;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Client.Messages;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// The server's yes-or-no questions and the client's answers, against messages taken from retail captures.
    /// </summary>
    [TestClass]
    public class ConfirmationMessageTests
    {
        [TestMethod]
        public void ARequest_ReadsARetailQuestion()
        {
            // A plain yes or no carries the question itself.
            var yesNo = Convert.FromHexString("B0F70000" + "FFBA0950" + "BE250000" + "74020000" + "07000000" + "71150000" +
                "2700576F756C6420796F75206C696B6520746F207374617274206120436172656E7A6920526163653F000000");

            Assert.IsTrue(ConfirmationRequest.TryParse(yesNo, out var request, out var length));
            Assert.AreEqual(yesNo.Length, length);
            Assert.AreEqual(new ConfirmationRequest(ConfirmationType.Yes_No, 0x1571, "Would you like to start a Carenzi Race?"), request);

            // An invitation to a fellowship carries the name of whoever asks.
            var fellowship = Convert.FromHexString("B0F70000" + "FFBA0950" + "E7240000" + "74020000" + "04000000" + "C3020000" + "050042726F746100");

            Assert.IsTrue(ConfirmationRequest.TryParse(fellowship, out request, out length));
            Assert.AreEqual(fellowship.Length, length);
            Assert.AreEqual(new ConfirmationRequest(ConfirmationType.Fellowship, 0x2C3, "Brota"), request);

            for (var cut = 0; cut < fellowship.Length - 1; cut++)
                Assert.IsFalse(ConfirmationRequest.TryParse(fellowship.AsSpan(0, cut), out _), $"{cut} bytes");

            // Another event isn't one.
            Assert.IsFalse(ConfirmationRequest.TryParse(Convert.FromHexString("B0F70000" + "FC251150" + "CC000000" + "76020000" + "07000000" + "14000000"), out _));
        }

        [TestMethod]
        public void AQuestionWithdrawn_ReadsARetailMessage()
        {
            var message = Convert.FromHexString("B0F70000" + "FC251150" + "D30F0000" + "76020000" + "04000000" + "AC030000");

            Assert.IsTrue(ConfirmationDone.TryParse(message, out var done, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual(new ConfirmationDone(ConfirmationType.Fellowship, 0x3AC), done);
            Assert.IsFalse(ConfirmationDone.TryParse(message.AsSpan(0, 23), out _));
        }

        [TestMethod]
        public void AnAnswer_HasTheRetailLayout()
        {
            // What follows the action's opcode, sequence and type in two retail answers: a no, and a yes.
            Assert.AreEqual("07000000" + "14000000" + "00000000", Convert.ToHexString(ConfirmationMessages.Response(ConfirmationType.Yes_No, 0x14, false)));
            Assert.AreEqual("04000000" + "AE020000" + "01000000", Convert.ToHexString(ConfirmationMessages.Response(ConfirmationType.Fellowship, 0x2AE, true)));
        }
    }
}
