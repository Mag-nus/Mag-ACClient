using System.Reflection;

namespace Mag_ACClient.UI.Tests
{
    internal static class DialogAnswers
    {
        /// <summary>
        /// Answers the dialog of a character screen as a click on its Yes/OK/Done or No/Cancel button does.
        /// </summary>
        public static void Answer(object screen, bool accept)
        {
            const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
            var host = (RetailDialogHost)screen.GetType().GetField("dialog", Hidden).GetValue(screen);
            typeof(RetailDialogHost).GetMethod(accept ? "TriggerConfirm" : "TriggerCancel", Hidden).Invoke(host, null);
        }
    }
}
