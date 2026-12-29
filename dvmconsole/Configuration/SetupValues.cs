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

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace dvmconsole
{
    /// <summary>
    /// The settings that belong to a codeplug rather than to this computer, as <see cref="SettingsManager"/> holds them
    /// while the codeplug is open: under the same names and by the same keys. Group settings and Toneboard pages are
    /// those of one codeplug, without its path.
    /// </summary>
    internal sealed class SetupValues
    {
        public Dictionary<string, ChannelPosition> ChannelPositions { get; set; } = new();
        public Dictionary<string, ChannelPosition> SystemStatusPositions { get; set; } = new();
        public Dictionary<string, ChannelPosition> WebStreamPositions { get; set; } = new();
        public Dictionary<string, List<SettingsManager.RegionFrame>> RegionFrames { get; set; } = new();

        public List<SettingsManager.AlertToneConfig> AlertTones { get; set; } = new();
        public Dictionary<string, string> ToolbarAlertTones { get; set; } = new();
        public List<SettingsManager.AlertToneScheduleConfig> AlertToneSchedules { get; set; } = new();
        public List<SettingsManager.TonePresetConfig> TonePresets { get; set; } = new();
        public List<SettingsManager.DtmfPresetConfig> DtmfPresets { get; set; } = new();
        public List<ToneboardPage> ToneboardPages { get; set; } = new();

        public Dictionary<string, double> ChannelVolumes { get; set; } = new();
        public Dictionary<string, bool> SelectableEncryptionStates { get; set; } = new();
        public Dictionary<string, double> WebStreamVolumes { get; set; } = new();
        public Dictionary<string, TarChannelConfig> TarChannelConfigs { get; set; } = new();

        public List<string> HiddenResourceZones { get; set; } = new();
        public List<string> ResourceZoneOrder { get; set; } = new();
        public List<string> SelectedChannels { get; set; } = new();
        public List<string> SelectedWebStreams { get; set; } = new();

        public Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> PatchGroupMemberships { get; set; } = new();
        public Dictionary<string, bool> PatchGroupModes { get; set; } = new();
        public Dictionary<string, bool> PatchGroupEnabledStates { get; set; } = new();

        /*
        ** Methods
        */

        /// <summary>
        /// Values as JSON, to compare them and to copy them. Times keep the kind they have.
        /// </summary>
        internal JObject ToJson() => JObject.FromObject(this);

        internal SetupValues Clone() => JsonConvert.DeserializeObject<SetupValues>(JsonConvert.SerializeObject(this),
            new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace });

        internal bool SameAs(SetupValues other) => other != null && JToken.DeepEquals(ToJson(), other.ToJson());
    }
}
