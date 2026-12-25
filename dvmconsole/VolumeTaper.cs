// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2026 DVMProject Authors
*
*/

namespace dvmconsole
{
    /// <summary>
    /// Maps volume slider positions to gain so that equal movements sound like equal steps.
    /// </summary>
    /// <remarks>Settings keep storing the gain, 0 to 4, so saved volumes sound the same as before.</remarks>
    internal static class VolumeTaper
    {
        public const double MAX_GAIN = 4.0;
        public const double POSITION_STEP = 0.02;

        /// <summary>
        /// Slider position of unity gain.
        /// </summary>
        public static readonly double UnityPosition = ToPosition(1.0);

        /// <summary>
        /// Gets the gain for a slider position from 0 to 1.
        /// </summary>
        public static double ToGain(double position)
        {
            position = Math.Clamp(position, 0.0, 1.0);
            // Unity falls between two steps, so the nearest one is made exact.
            if (Math.Abs(position - UnityPosition) < POSITION_STEP / 2)
                return 1.0;
            return MAX_GAIN * position * position * position;
        }

        /// <summary>
        /// Gets the slider position, 0 to 1, for a gain.
        /// </summary>
        public static double ToPosition(double gain) => Math.Cbrt(Normalize(gain) / MAX_GAIN);

        /// <summary>
        /// Limits a gain to the supported range.
        /// </summary>
        public static double Normalize(double gain) => double.IsFinite(gain) ? Math.Clamp(gain, 0.0, MAX_GAIN) : 1.0;

        /// <summary>
        /// Describes a gain in decibels.
        /// </summary>
        public static string Describe(double gain) =>
            gain <= 0.0001 ? "muted" : $"{20 * Math.Log10(gain):+0.0;-0.0;0.0} dB";
    }
}
