using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using GlamourLens.Core.Game;
using GlamourLens.Core.Mcp;
using Newtonsoft.Json.Linq;
using static GlamourLens.Core.Mcp.Schema;
using static GlamourLens.Core.Game.FittingRoom;
using Bone = (string, System.Numerics.Vector3, System.Numerics.Vector3, System.Numerics.Vector3, bool, bool, bool, System.Numerics.Vector3, bool);

namespace GlamourLens;

internal sealed class FittingRoomEffects
{
    private Guid? temporary;
    private nint owner;
    private float? originalY;
    private float appliedY;
    private bool designApplied;
    private nint scaledModel;
    private Vector3 previousScale;
    private Vector3 appliedScale;

    public IEnumerable<ToolDefinition> Tools()
    {

        yield return new("rotate_try_on", ToolKind.Display,
            "Rotate the open Try On preview relative to its current view. Use 90 for a quarter turn, 180 for the opposite side, or a negative angle to reverse.",
            Object(("degrees", Num("Relative horizontal angle from -360 to 360 degrees"), true)),
            async (a, ct) =>
            {
                var degrees = a.GetNumber("degrees") ?? throw new ToolRefusal("Degrees required.");
                var radians = RotationRadians(degrees);
                await Svc.Framework.RunOnFrameworkThread(() => Rotate(radians, ct));
                await Svc.Framework.DelayTicks(3, ct);
                Plugin.Toast($"AI: Try On → rotate {degrees}°");
                return ToolResult.Json(new { degrees, target = "Try On" });
            });

        yield return new("inspect_try_on_effects", ToolKind.Read,
            "Compare rendered player and fitting-room model fingerprints, skeleton scale and draw height.",
            Object(), async (_, _) => ToolResult.Json(await Svc.Framework.RunOnFrameworkThread(Inspect)));

        yield return new("preview_try_on_effects", ToolKind.Display,
            "Apply one saved Glamourer appearance, Customize+ profile/template, or vertical heel offset to open Try On only. " +
            "Choose one effect per call. Customize+ requires Apply in Try On off. Linked designs and mod settings excluded.",
            Object(("design", Str("Saved Glamourer design UUID"), false),
                ("profile", Str("Customize+ profile UUID"), false),
                ("template", Str("Optional single template UUID in that profile"), false),
                ("copySimpleHeels", Bool("Copy the current Simple Heels vertical offset from the player"), false),
                ("heels", Num("Vertical adjustment in game units, -1 to 1"), false)),
            async (a, ct) => ToolResult.Json(await Svc.Framework.RunOnFrameworkThread(() =>
            {
                Check(ct);
                var height = a.GetNumber("heels");
                if (a.GetBool("copySimpleHeels", false))
                {
                    if (height.HasValue) throw new ToolRefusal("Choose heels or copySimpleHeels.");
                    var (normal, current) = PreviewMods.HeelOffsets();
                    height = current ?? normal;
                }
                var result = Apply(a.GetString("design"), a.GetString("profile"), a.GetString("template"), height);
                Plugin.Toast("AI: Try On → " + result);
                return new { requested = result, target = "Try On", visibleChangeVerified = false };
            })));

        yield return new("clear_try_on_effects", ToolKind.Display,
            "Release GlamourLens temporary profile and heel adjustment and revert the fitting-room Glamourer state.",
            Object(), async (_, ct) => ToolResult.Json(await Svc.Framework.RunOnFrameworkThread(() =>
            {
                Check(ct);
                Clear();
                Plugin.Toast("AI: Cleared Try On effects");
                return new { cleared = true };
            })));
    }

    private static void Check(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (GameReads.DisplayBlockedReason() is { } reason) throw new ToolRefusal(reason);
    }

    private static void Require(string plugin, string version)
    {
        if (!Svc.PluginInterface.InstalledPlugins.Any(p => p.IsLoaded && p.InternalName == plugin && p.Version.ToString() == version))
            throw new ToolRefusal($"Preview isolation was checked only for {plugin} {version}. Other versions are disabled.");
    }

    internal static unsafe Character* Current()
    {
        var agent = AgentTryon.Instance();
        if (agent == null || !agent->IsAgentActive() || Svc.Objects.Length <= PreviewIndex
            || Svc.Objects[PreviewIndex] is not { } obj || Svc.Objects.LocalPlayer is not { } player) return null;
        var character = agent->CharaView.GetCharacter();
        if (!Matches(obj.ObjectIndex, obj.Address, (nint)character, player.Address)
            || character->ObjectIndex != PreviewIndex || character->DrawObject == null
            || character->DrawObject == ((Character*)player.Address)->DrawObject) return null;
        return character;
    }

    private static unsafe void Rotate(float radians, CancellationToken ct)
    {
        Check(ct);
        var agent = AgentTryon.Instance();
        if (agent == null || Current() == null || agent->CharaView.Camera == null)
            throw new ToolRefusal("Open Try On and wait for the model and camera to load.");
        agent->CharaView.SetCameraYawAndPitch(radians * 100f, 0); // Try On consumes hundredths of a radian.
    }

    private static unsafe object Inspect()
    {
        var preview = Current();
        if (preview == null || Svc.Objects.LocalPlayer is not { } player)
            throw new ToolRefusal("Both models must be loaded.");
        return new { player = Model((Character*)player.Address), preview = Model(preview) };
    }

    private static unsafe object Model(Character* actor)
    {
        var human = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Human*)actor->DrawObject;
        if (human == null || human->GetModelType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase.ModelType.Human)
            throw new ToolRefusal("A human model is required.");
        // Customize+ applies n_root to the scene object and j_kao to the skeletal pose.
        float? headX = null;
        var skeleton = human->Skeleton;
        if (skeleton != null && skeleton->PartialSkeletonCount > 0 && skeleton->PartialSkeletons != null)
        {
            var pose = skeleton->PartialSkeletons[0].GetHavokPose(0);
            if (pose != null && pose->Skeleton != null && pose->Skeleton->Bones.Data != null &&
                pose->ModelPose.Data != null && pose->Skeleton->Bones.Length is > 0 and < 2048)
            {
                for (var i = 0; i < Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length); i++)
                {
                    if (pose->Skeleton->Bones[i].Name.String != "j_kao") continue;
                    headX = pose->ModelPose[i].Scale.X;
                    break;
                }
            }
        }
        var gear = new HashCode();
        gear.AddBytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes(human->EquipmentModels));
        var body = new HashCode();
        body.AddBytes(new ReadOnlySpan<byte>(&human->Customize, sizeof(FFXIVClientStructs.FFXIV.Client.Game.Character.CustomizeData)));
        return new { yaw = actor->Rotation, headX, gear = gear.ToHashCode(), body = body.ToHashCode(), rootX = human->Scale.X,
            rootY = human->Scale.Y, rootZ = human->Scale.Z, height = actor->DrawOffset.Y };
    }

    private unsafe Character* Target()
    {
        var actor = Current();
        if (actor == null || (owner != 0 && owner != (nint)actor))
            throw new ToolRefusal("Open Try On and wait for its separate character to load.");
        owner = (nint)actor;
        return actor;
    }

    private unsafe string Apply(string? design, string? profile, string? template, double? heels)
    {
        if ((design != null ? 1 : 0) + (profile != null ? 1 : 0) + (heels != null ? 1 : 0) != 1
            || template != null && profile == null)
            throw new ToolRefusal("Specify design, profile (optionally with template), or heels.");
        Target();
        if (design != null)
        {
            Require("Glamourer", "1.7.1.3");
            if (!Guid.TryParse(design, out var id) || Integrations.GlamourerDesign(id) is not { } saved)
                throw new ToolRefusal("Use a saved UUID from list_glamourer_designs.");
            // Without Identifier the converter loads DesignBase, never a linked Design.
            // Saved designs use v2, but the standalone DesignBase reader requires v1.
            var appearance = new JObject { ["FileVersion"] = 1 };
            foreach (var key in new[] { "Equipment", "Bonus", "Customize", "Parameters", "Materials" })
                if (saved[key] is { } value) appearance[key] = value.DeepClone();
            if (appearance["Customize"] is not JObject || appearance["Equipment"] is not JObject)
                throw new ToolRefusal("Unsupported Glamourer design format.");
            Target();
            // Once | Equipment | Customization, no lock.
            var code = Svc.PluginInterface.GetIpcSubscriber<object, int, uint, ulong, int>("Glamourer.ApplyState").InvokeFunc(appearance, PreviewIndex, 0, 7);
            if (code != 0) throw new ToolRefusal($"Glamourer returned {code}.");
            designApplied = true;
            return "Glamourer appearance (changes requiring a model rebuild may not render)";
        }
        if (profile != null)
        {
            Require("CustomizePlus", "2.2.1.3");
            if (!Guid.TryParse(profile, out var id)) throw new ToolRefusal("Expected a Customize+ profile UUID.");
            // The IPC has no setting query. Read only the saved routing flag, never edit it.
            var directory = Svc.PluginInterface.ConfigDirectory.Parent;
            if (directory == null) throw new ToolRefusal("Customize+ configuration directory unavailable.");
            var config = JObject.Parse(File.ReadAllText(Path.Combine(directory.FullName, "CustomizePlus.json")));
            if ((bool?)config["ProfileApplicationSettings"]?["ApplyInTryOn"] != false)
                throw new ToolRefusal("Turn off Customize+ → Apply Profiles in Try-On Window and wait for it to save. Otherwise Customize+ uses the player profile.");
            var json = ProfileData(id, template);
            var scale = RootScale(json);
            RemoveProfile();
            Target();
            var (code, created) = Svc.PluginInterface.GetIpcSubscriber<ushort, string, (int, Guid?)>("CustomizePlus.Profile.SetTemporaryProfileOnCharacter").InvokeFunc(PreviewIndex, json);
            if (code != 0 || created == null || created == Guid.Empty) throw new ToolRefusal($"Customize+ returned {code}.");
            temporary = created;
            if (scale is { } requested)
            {
                var model = Target()->DrawObject;
                scaledModel = (nint)model;
                previousScale = model->Scale;
                appliedScale = requested;
                model->Scale = requested;
            }
            return "temporary Customize+ profile (requires Apply in Try On off)";
        }
        if (heels is not double y || !ValidHeight(y)) throw new ToolRefusal("Use a height between -1 and 1.");
        var actor = Target();
        var offset = actor->DrawOffset;
        if (originalY == null || offset.Y != appliedY) originalY = offset.Y;
        appliedY = originalY.Value + (float)y;
        actor->SetDrawOffset(offset.X, appliedY, offset.Z);
        return "vertical heel adjustment";
    }

    private static string ProfileData(Guid profile, string? template)
    {
        if (template == null)
        {
            var (status, json) = Svc.PluginInterface.GetIpcSubscriber<Guid, (int, string?)>("CustomizePlus.Profile.GetByUniqueId").InvokeFunc(profile);
            if (status != 0 || string.IsNullOrEmpty(json)) throw new ToolRefusal("Customize+ profile unavailable.");
            return json;
        }
        if (!Guid.TryParse(template, out var id)) throw new ToolRefusal("Expected a template UUID.");
        var (code, list) = Svc.PluginInterface.GetIpcSubscriber<Guid, (int, List<(Guid, string, List<Bone>, bool)>?)>("CustomizePlus.Profile.GetTemplates").InvokeFunc(profile);
        if (code != 0 || list == null || list.Find(t => t.Item1 == id).Item3 is not { } bones)
            throw new ToolRefusal("Template not found in this profile.");
        var mapped = bones.ToDictionary(b => b.Item1, b => new
        {
            Translation = b.Item2, Rotation = b.Item3, Scaling = b.Item4, PropagateTranslation = b.Item5,
            PropagateRotation = b.Item6, PropagateScale = b.Item7, ChildScaling = b.Item8, ChildScaleIndependent = b.Item9
        });
        return Newtonsoft.Json.JsonConvert.SerializeObject(new { Bones = mapped });
    }

    // Customize+ skips root scaling for special actors. Never dereference a cached address.
    private unsafe void RestoreScale()
    {
        if (scaledModel == 0) return;
        var actor = Current();
        if (actor != null && (nint)actor == owner && (nint)actor->DrawObject == scaledModel &&
            (Vector3)actor->DrawObject->Scale == appliedScale)
            actor->DrawObject->Scale = previousScale;
        scaledModel = 0;
    }

    private void RemoveProfile()
    {
        RestoreScale();
        if (temporary is not Guid id) return;
        Require("CustomizePlus", "2.2.1.3");
        var code = Svc.PluginInterface.GetIpcSubscriber<Guid, int>("CustomizePlus.Profile.DeleteTemporaryProfileByUniqueId").InvokeFunc(id);
        if (code != 0 && code != 3) throw new ToolRefusal($"Customize+ cleanup returned {code}.");
        temporary = null;
    }

    private unsafe void Clear()
    {
        RemoveProfile();
        if (owner == 0) return;
        var actor = Current();
        if (actor != null && (nint)actor == owner)
        {
            var offset = actor->DrawOffset;
            if (originalY.HasValue && offset.Y == appliedY)
                actor->SetDrawOffset(offset.X, originalY.Value, offset.Z);
            if (designApplied)
            {
                Require("Glamourer", "1.7.1.3");
                Target();
                var code = Svc.PluginInterface.GetIpcSubscriber<int, uint, ulong, int>("Glamourer.RevertState").InvokeFunc(PreviewIndex, 0, 6);
                if (code != 0) throw new ToolRefusal($"Glamourer revert returned {code}.");
            }
        }
        owner = 0;
        originalY = null;
        designApplied = false;
    }

    public unsafe void Update(bool stopping = false)
    {
        if (owner == 0) return;
        var actor = Current();
        if (!stopping && (nint)actor == owner)
        {
            if (scaledModel != 0 && (nint)actor->DrawObject == scaledModel &&
                (Vector3)actor->DrawObject->Scale == previousScale && previousScale != appliedScale)
                actor->DrawObject->Scale = appliedScale;
            return;
        }
        try { Clear(); }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "Unable to clean up Try On effects.");
            owner = 0;
            originalY = null;
            designApplied = false;
        }
    }
}
