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
    /// Which codeplug the setup in <see cref="SettingsManager"/> is for: one the console keeps, or one it runs straight
    /// from its file. All of it is empty when nothing is known, as in settings from an earlier version.
    /// </summary>
    public sealed class SetupOwner
    {
        /// <summary>Path of a codeplug that isn't kept.</summary>
        public string File { get; set; }
        /// <summary>Folder name of a codeplug the console keeps.</summary>
        public string Folder { get; set; }
        /// <summary>ID of that codeplug, which tells it from another that has a folder of the same name later.</summary>
        public string InstanceId { get; set; }
        /// <summary>Version of its console.json that the setup was last read from or written to (SHA-256).</summary>
        public string Digest { get; set; }
    }
}
