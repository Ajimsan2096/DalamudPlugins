using System.Collections.Generic;
using System.Text.RegularExpressions;
using static ModCurator.Text;

namespace ModCurator.Data;

/// <summary>What an Endwalker hair texture is: the mask (_s) or the normal map (_n).</summary>
public enum HairRole
{
    None,
    Mask,
    Normal,
}
