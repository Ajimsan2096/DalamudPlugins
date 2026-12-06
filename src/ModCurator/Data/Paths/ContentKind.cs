using System.Collections.Generic;
using System.Text.RegularExpressions;
using static ModCurator.Text;

namespace ModCurator.Data;

/// <summary>What a game file is for, worked out from its path inside the game data.</summary>
public enum ContentKind
{
    Unknown,
    Body,
    Face,
    Eyes,
    FacePaint,
    Hair,
    Ears,
    Tail,
    Skeleton,
    GearHead,
    GearBody,
    GearHands,
    GearLegs,
    GearFeet,
    Accessory,
    Weapon,
    Animation,
    Vfx,
    Sound,
    Ui,
    World,
    Creature,
    Shader,
}
