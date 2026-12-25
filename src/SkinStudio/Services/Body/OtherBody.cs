using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SkinStudio.Body;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Services;

/// <summary>Brings to the body that was read the layers made on another one, when that one was read some time too.</summary>
internal sealed class OtherBody
{
    private sealed record Before(Layer State, Seen Image, int Mask)
    {
        public static Before Of(Layer l) => new(l.Snapshot(), Seen.Now(l.Image?.Pixels), l.Mask?.Revision ?? 0);

        public bool Still(Layer l) =>
            LayerLook.Stored(State, l) && ReferenceEquals(State.Mask, l.Mask) && Mask == (l.Mask?.Revision ?? 0) && Seen.Now(l.Image?.Pixels).Same(Image);
    }

    private readonly Workspace ws;
    private readonly Func<SavedBody?> madeOn;
    private readonly Dictionary<(string From, string Key, bool Sticker), (KnownBody Body, string Skin)?> known = new();
    private (object? Bodies, object? Scan, object? MadeOn) knownFor;

    public BodyStore Store { get; }
    public bool Working { get; private set; }

    public OtherBody(Workspace ws, BodyStore store, Func<SavedBody?> madeOn)
    {
        this.ws = ws;
        this.madeOn = madeOn;
        Store = store;
    }

    /// <summary>The body a layer is still placed for, and its skin there. Null when it is in its place, or that body was never read.</summary>
    public (KnownBody Body, string Skin)? Origin(Layer l)
    {
        if (ws.Scan is not { Shape: { } shape } scan || ws.Scanning)
            return null;
        var sticker = l.Mode == PlacementMode.Projected;
        if (l.From.Length == 0 && (sticker || !SkinRemap.NoSkin(l, scan.Skins)) || !sticker && !BodyMove.CanMove(l))
            return null;
        var state = (Store.Bodies, scan, madeOn());
        if (!ReferenceEquals(knownFor.Bodies, state.Bodies) || !ReferenceEquals(knownFor.Scan, state.scan) || !ReferenceEquals(knownFor.MadeOn, state.Item3))
        {
            known.Clear();
            knownFor = state;
        }
        var id = (l.From, l.GroupKey, sticker);
        return known.TryGetValue(id, out var found) ? found : known[id] = Look(l, sticker);
    }

    private (KnownBody, string)? Look(Layer l, bool sticker)
    {
        if (l.From.Length == 0)
            return Store.Named(l.GroupKey) is { } named ? (named, l.GroupKey) : null;
        if (madeOn() is not { } body || body.From(l.From) is not { LaidOut: { } layout } skin)
            return Store.Exactly(l.From);
        return Store.Find(layout, body.ModelFor(skin), sticker) is { } b ? (b, SkinIn(b, layout, skin.Key)) : null;
    }

    private static string SkinIn(KnownBody b, UvLayout layout, string key) =>
        b.Skins.Where(s => s.Layout.Same(layout)).OrderByDescending(s => s.Key == key).First().Key;

    /// <summary>The layers that are still where another body had them.</summary>
    public List<Layer> Waiting => ws.Layers.Where(l => l.Image != null && Origin(l) != null).ToList();

    /// <summary>The bodies a picture of a skin can have been made for: those laid out in another way.</summary>
    public List<(KnownBody Body, string Skin)> Others(SkinGroup skin) =>
        skin.IsFace ? new() : Store.Bodies.Select(b => (Body: b, Skin: b.Skins.Where(s => s.Slots.Intersect(skin.Slots).Any()).OrderByDescending(s => s.Slots.Intersect(skin.Slots).Count()).FirstOrDefault()))
                                   .Where(b => b.Skin.Key != null && !b.Skin.Layout.Same(skin.Layout)).Select(b => (b.Body, b.Skin.Key)).ToList();

    public void Bring(IEnumerable<Layer> layers) =>
        Start(layers.Select(l => (Layer: l, Origin: Origin(l))).Where(x => x.Origin != null).Select(x => (x.Layer, x.Layer.Snapshot(), x.Origin!.Value.Body, x.Origin.Value.Skin)).ToList());

    /// <summary>For a picture as big as the skin's texture, made for another body.</summary>
    public void Bring(Layer picture, KnownBody body, string skin)
    {
        var whole = picture.Snapshot();
        (whole.Center, whole.Size, whole.Rotation, whole.Bend, whole.Mirror) = (new System.Numerics.Vector2(0.5f), System.Numerics.Vector2.One, 0f, 0f, false);
        Start(new() { (picture, whole, body, skin) });
    }

    private void Start(List<(Layer Layer, Layer As, KnownBody Body, string Skin)> layers)
    {
        if (Working || ws.Scanning || ws.Scan is not { Shape: { } now } scan)
            return;
        ws.Settle();
        layers = layers.Where(x => x.Layer.Image != null).Select(x =>
        {
            // What was being painted is in the layer only now.
            (x.As.Image, x.As.Mask) = (x.Layer.Image, x.Layer.Mask);
            return x;
        }).ToList();
        if (layers.Count == 0)
            return;
        Working = true;
        var before = layers.ToDictionary(x => x.Layer.Id, x => Before.Of(x.Layer));
        (int, int)? Size(string key, LayerKind kind) => scan.Skins.FirstOrDefault(g => g.Key == key)?.TextureFor(kind)?.Image is { } t ? (t.Width, t.Height) : null;
        var started = DateTime.UtcNow;
        Task.Run(() =>
        {
            var moved = new List<MovedLayer>();
            var unknown = 0;
            foreach (var group in layers.GroupBy(x => x.Body))
            {
                if (Store.Load(group.Key) is not { } from || !from.Meets(now))
                {
                    unknown += group.Count();
                    continue;
                }
                moved.AddRange(BodyMove.Run(from, now, Size, group.Select(x => (x.As, x.Skin)).ToList()));
            }
            // Painted layers have their own file; the others need one.
            foreach (var l in moved.SelectMany(m => m.Into).Where(l => l.ImagePath.Length == 0 && !l.Painted && l.Image != null))
                l.ImagePath = MakeupFiles.Write(l.Image!);
            return (Moved: moved, Unknown: unknown);
        }).ContinueWith(t => Plugin.Framework.RunOnFrameworkThread(() =>
        {
            Working = false;
            if (t.IsFaulted)
            {
                DiagLog.Warning(t.Exception!, "Body Studio: could not bring layers to another body");
                Plugin.Notify(TF("The layers could not be brought to this body: {0}", "No se pudieron traer las capas a este cuerpo: {0}", t.Exception?.InnerException?.Message ?? "?"), true);
                return;
            }
            if (ReferenceEquals(ws.Scan, scan))
                Finish(t.Result.Moved, t.Result.Unknown, before, DateTime.UtcNow - started);
        }), TaskScheduler.Default);
    }

    private void Finish(List<MovedLayer> moved, int unknown, Dictionary<Guid, Before> before, TimeSpan time)
    {
        ws.Settle();
        var same = moved.Where(m => ws.Editor.Find(m.Id) is { } l && before[m.Id].Still(l)).ToList();
        var here = same.Where(m => m.Into.Count > 0).ToList();
        foreach (var l in here.Where(m => m.Covered < BodyMove.Whole).SelectMany(m => m.Into))
            l.CheckPlace = true;
        ws.Editor.Exchange(here.Select(m => (m.Id, (IReadOnlyList<Layer>)m.Into)).ToList());
        int part = here.Count(m => m.Covered < BodyMove.Whole), none = same.Count - here.Count, changed = moved.Count - same.Count;
        DiagLog.Info($"Body Studio: {here.Count} layer(s) brought from another body in {time.TotalMilliseconds:F0} ms ({part} in part, {none} with no place, {unknown} from a body that can't be compared, {changed} changed meanwhile)");
        var text = new List<string>();
        if (here.Count > 0)
            text.Add(TF("{0} layer(s) are now in their place on this body. Ctrl+Z takes them back.", "{0} capa(s) ya están en su sitio en este cuerpo. Ctrl+Z las devuelve.", here.Count));
        if (part > 0)
            text.Add(TF("A part of {0} has no place on this body: look at them.", "Una parte de {0} no tiene sitio en este cuerpo: revísalas.", part));
        if (none > 0)
            text.Add(TF("{0} stay as they were: nothing of them has a place on this body.", "{0} se quedan como estaban: nada de ellas tiene sitio en este cuerpo.", none));
        if (unknown > 0)
            text.Add(TF("{0} stay as they were: that body is of another race or gender and can't be compared with this one.",
                        "{0} se quedan como estaban: ese cuerpo es de otra raza o género y no se puede comparar con este.", unknown));
        if (changed > 0)
            text.Add(TF("{0} stay as they were: you changed them meanwhile. Do it again.", "{0} se quedan como estaban: las cambiaste mientras tanto. Vuelve a hacerlo.", changed));
        Plugin.Notify(string.Join("\n", text), part + none + unknown + changed > 0);
    }

    public string NameOf(KnownBody b)
    {
        var name = b.Name.Length > 0 ? b.Name : T("The game's own body", "El cuerpo del propio juego");
        return ws.Scan?.Shape is { } now && string.Equals(now.Model, b.Model, StringComparison.OrdinalIgnoreCase) ? name : $"{name} ({ModelName(b.Model)})";
    }

    /// <summary>"c0201": two digits for the race and two for the kind; odd races are male and even ones female.</summary>
    private static string ModelName(string model) =>
        model.Length == 5 && int.TryParse(model.AsSpan(1, 2), out var race) ? (race % 2 == 0 ? T("female", "femenino") : T("male", "masculino")) + " " + model : model;
}
