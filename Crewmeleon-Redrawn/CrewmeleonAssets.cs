using MiraAPI.Utilities.Assets;
using UnityEngine;

namespace CrewmeleonRedrawn;

public static class CrewmeleonAssets
{
    private const string SpritesPath = "Crewmeleon-Redrawn.Resources.Sprites";
    private const string SoundsPath = "Crewmeleon-Redrawn.Resources.Sounds";

    public static readonly LoadableAsset<Sprite> GamemodeIcon = GetAsset(SpritesPath + ".UI.CrewmeleonGamemodeIcon.png");
    
    private const string ButtonSpritesPath = SpritesPath + ".Buttons";
    public static readonly LoadableAsset<Sprite> LockButton         = GetAsset(ButtonSpritesPath + ".Lock.png");
    public static readonly LoadableAsset<Sprite> UnlockButton       = GetAsset(ButtonSpritesPath + ".Unlock.png");
    public static readonly LoadableAsset<Sprite> PaintButton        = GetAsset(ButtonSpritesPath + ".Paint.png");
    public static readonly LoadableAsset<Sprite> SpectateButton     = GetAsset(ButtonSpritesPath + ".Spectate.png");
    public static readonly LoadableAsset<Sprite> PickColorButton    = GetAsset(ButtonSpritesPath + ".PickColor.png");
    public static readonly LoadableAsset<Sprite> TauntButton        = GetAsset(ButtonSpritesPath + ".Taunt.png");
    public static readonly LoadableAsset<Sprite> ShotgunButton      = GetAsset(ButtonSpritesPath + ".Shotgun.png");

    private const string PaintingUISpritesPath = SpritesPath + ".UI.Painting";
    public static readonly LoadableAsset<Sprite> PlayerSprite           = GetAsset(PaintingUISpritesPath + ".PlayerSprite.png");
    public static readonly LoadableAsset<Sprite> PlayerSpriteOutline    = GetAsset(PaintingUISpritesPath + ".PlayerOutline.png");
    public static readonly LoadableAsset<Sprite> ZoomFrame              = GetAsset(PaintingUISpritesPath + ".ZoomFrame.png");
    public static readonly LoadableAsset<Sprite> ColorWheel             = GetAsset(PaintingUISpritesPath + ".ColorWheel.png");
    public static readonly LoadableAsset<Sprite> BrushCursor            = GetAsset(PaintingUISpritesPath + ".BrushCursor.png");
    public static readonly LoadableAsset<Sprite> ColorSwatch            = GetAsset(PaintingUISpritesPath + ".ColorSwatch.png");

    private const string ShotgunSpritesPath = SpritesPath + ".Shotgun";
    public static readonly LoadableAsset<Sprite> Shotgun            = GetAsset(ShotgunSpritesPath + ".Shotgun.png");
    public static readonly LoadableAsset<Sprite> SplatterShotgun    = GetAsset(ShotgunSpritesPath + ".SplatterShotgun.png");
    public static readonly LoadableAsset<Sprite> MuzzleFlash        = GetAsset(ShotgunSpritesPath + ".MuzzleFlash.png");
    public static readonly LoadableAsset<Sprite> Hands              = GetAsset(ShotgunSpritesPath + ".Hands.png");
    public static readonly LoadableAsset<Sprite> TargetSprite       = GetAsset(ShotgunSpritesPath + ".Target.png");
    
    public static readonly LoadableAsset<AudioClip> ShotgunFireSound = GetAudio(SoundsPath + ".Shotgun.wav");
    
    private const string SplatterSpritesPath = SpritesPath + ".Splatters";
    public static readonly List<LoadableAsset<Sprite>> SplatterSprites =
    [
        GetAsset(SplatterSpritesPath + ".Splatter1.png"),
        GetAsset(SplatterSpritesPath + ".Splatter2.png"),
        GetAsset(SplatterSpritesPath + ".Splatter3.png"),
        GetAsset(SplatterSpritesPath + ".Splatter4.png"),
    ];

    public static readonly List<LoadableAsset<AudioClip>> TauntSounds =
    [
        GetAudio(SoundsPath + ".Taunt1.wav"),
        GetAudio(SoundsPath + ".Taunt2.wav"),
        GetAudio(SoundsPath + ".Taunt3.wav"),
        GetAudio(SoundsPath + ".Taunt4.wav"),
        GetAudio(SoundsPath + ".Taunt5.wav"),
        GetAudio(SoundsPath + ".Taunt6.wav"),
        GetAudio(SoundsPath + ".Taunt7.wav"),
        GetAudio(SoundsPath + ".Taunt8.wav"),
        GetAudio(SoundsPath + ".Taunt9.wav"),
    ];
    
    public static readonly LoadableAsset<AudioClip> AutomatedTauntSound = GetAudio(SoundsPath + ".whistle.wav");
    
    private const string CrewmateRulesPath = SpritesPath + ".Intro.Crewmates";
    public static readonly List<LoadableAsset<Sprite>> CrewmateRules =
    [
        GetAsset(CrewmateRulesPath + ".image1.png", pixelsPerUnit: 600),
        GetAsset(CrewmateRulesPath + ".image2.png", pixelsPerUnit: 400),
        GetAsset(CrewmateRulesPath + ".image3.png", pixelsPerUnit: 400)
    ];
    
    private const string ImpostorRulesPath = SpritesPath + ".Intro.Impostors";
    public static readonly List<LoadableAsset<Sprite>> ImpostorRules =
    [
        GetAsset(ImpostorRulesPath + ".image1.png", pixelsPerUnit: 300),
        GetAsset(ImpostorRulesPath + ".image2.png", pixelsPerUnit: 350),
        GetAsset(ImpostorRulesPath + ".image3.png", pixelsPerUnit: 400)
    ];
    
    
    /// <summary>
    /// Shorthand method for creating a <see cref="LoadableResourceAsset"/> with the mod assembly provided.
    /// </summary>
    private static LoadableResourceAsset GetAsset(string assetPath, float pixelsPerUnit = 100f) => new(assetPath, typeof(CrewmeleonRedrawnPlugin).Assembly, pixelsPerUnit);
    
    /// <summary>
    /// Shorthand method for creating a <see cref="LoadableAudioResourceAsset"/> with the mod assembly provided.
    /// </summary>
    private static LoadableAudioResourceAsset GetAudio(string audioPath) => new(audioPath, typeof(CrewmeleonRedrawnPlugin).Assembly);
}