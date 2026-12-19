using UnityEngine;

// TextMesh's legacy font material can render like overlay text. World signs
// instead sample the same font atlas with a depth-tested URP shader.
[RequireComponent(typeof(TextMesh), typeof(MeshRenderer))]
public sealed class WorldSignText : MonoBehaviour
{
    TextMesh lettering;
    Material signMaterial;

    void Awake()
    {
        lettering=GetComponent<TextMesh>();
        var renderer=GetComponent<MeshRenderer>();
        var shader=Resources.Load<Shader>("TougeWorldSignText");
        if (!shader || !shader.isSupported)
        {
            Debug.LogError("TOUGE world sign shader is unavailable.",this);
            renderer.enabled=false;
            return;
        }
        if (!lettering.font)
            lettering.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (!lettering.font)
        {
            renderer.enabled=false;
            return;
        }
        lettering.font.RequestCharactersInTexture(lettering.text,lettering.fontSize,lettering.fontStyle);
        signMaterial=new Material(shader) { name="Depth-tested world sign lettering" };
        renderer.sharedMaterial=signMaterial;
        RefreshAtlas(lettering.font);
        Font.textureRebuilt+=RefreshAtlas;
    }

    void RefreshAtlas(Font font)
    {
        // Dynamic font textures may be replaced while other signs populate
        // their glyphs; keep each sign material bound to the current atlas.
        if (signMaterial && lettering && font==lettering.font && font.material)
            signMaterial.mainTexture=font.material.mainTexture;
    }

    void OnDestroy()
    {
        Font.textureRebuilt-=RefreshAtlas;
        if (signMaterial) Destroy(signMaterial);
    }
}
