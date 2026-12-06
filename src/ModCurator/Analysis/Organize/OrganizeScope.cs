using System.Collections.Generic;
using System.Linq;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator.Analysis;

public enum OrganizeScope
{
    /// <summary>Only mods in the root of the list.</summary>
    Root,
    /// <summary>Root mods and mods inside a folder that holds another type of content.</summary>
    Misplaced,
    /// <summary>Also mods in mixed folders (folders with no clear type).</summary>
    Everything,
}
