/*
    Copyright (c) 2017 Marcin Szeniak (https://github.com/Klocman/)
    Apache License Version 2.0
*/

using System.Drawing;
using System.Runtime.InteropServices;

namespace Klocman.Extensions
{
    public static class IconExtensions
    {
        private const uint MbOk = 0x00000000;
        private const uint MbIconHand = 0x00000010;
        private const uint MbIconQuestion = 0x00000020;
        private const uint MbIconExclamation = 0x00000030;
        private const uint MbIconAsterisk = 0x00000040;

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool MessageBeep(uint uType);

        /// <summary>
        ///     Useful only with icons from the SystemIcons class. Plays corresponding Windows system sounds via MessageBeep.
        /// </summary>
        public static void PlayCorrespondingSystemSound(this Icon iconSet)
        {
            if (iconSet == null) return;

            if (iconSet.Equals(SystemIcons.Error) || iconSet.Equals(SystemIcons.Hand))
            {
                MessageBeep(MbIconHand);
            }
            else if (iconSet.Equals(SystemIcons.Warning) || iconSet.Equals(SystemIcons.Exclamation))
            {
                MessageBeep(MbIconExclamation);
            }
            else if (iconSet.Equals(SystemIcons.Asterisk) || iconSet.Equals(SystemIcons.Application))
            {
                MessageBeep(MbIconAsterisk);
            }
            else if (iconSet.Equals(SystemIcons.Question))
            {
                MessageBeep(MbIconQuestion);
            }
            else if (iconSet.Equals(SystemIcons.Shield))
            {
                MessageBeep(MbOk);
            }
        }
    }
}
