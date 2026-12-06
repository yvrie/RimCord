using System;
using System.Collections.Generic;

namespace RimCord.Core
{
    public enum ArtworkPolicy
    {
        BuiltInOnly,
        AllowExternalUrls,
    }

    public sealed class IntegrationPrefs
    {
        public const int MaxBias = 30;

        public bool Enabled = true;
        public bool Events = true;
        public bool Activities = true;
        public bool Placeholders = true;
        public ArtworkPolicy Artwork = ArtworkPolicy.BuiltInOnly;
        public int PriorityBias;

        public IntegrationPrefs Clone() => (IntegrationPrefs)MemberwiseClone();

        public bool IsDefault => Enabled && Events && Activities && Placeholders && Artwork == ArtworkPolicy.BuiltInOnly && PriorityBias == 0;

        public void Sanitize() => PriorityBias = PriorityBias < -MaxBias ? -MaxBias : PriorityBias > MaxBias ? MaxBias : PriorityBias;
    }
}
