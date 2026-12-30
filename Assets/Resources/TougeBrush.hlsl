#ifndef TOUGE_BRUSH_INCLUDED
#define TOUGE_BRUSH_INCLUDED

// x = strength, y = wrapped distance. Keep the two ink passes in sync.
float4 _TougeInkMotion;

// Rows of broken, tapered marks. The starting point, edge, width and
// length vary per row. The second component is a fine trailing filament.
float2 BrushStrokes(float2 p)
{
    float row=floor(p.x);
    float3 h=frac((row+13.71)*float3(.1031,.11369,.13787));
    h=frac((h+h.yzx)*dot(h,h.zxy+23.71));
    float t=frac(p.y+h.x);
    float lengthMask=lerp(.21,.78,h.z);
    float u=t/lengthMask;
    float weight=smoothstep(0,.10,u)*(1-smoothstep(.18,1,u));
    float width=lerp(.042,.13,h.y)*weight;
    float aa=max(.012,fwidth(p.x)*.55);
    float across=frac(p.x)-.32-h.x*.32+(t-.5)*.14;
    float main=1-smoothstep(width-aa,width+aa,abs(across));
    float split=1-smoothstep(.025-aa,.025+aa,abs(across-.17));
    float fade=1-smoothstep(.24,.58,aa);
    return float2(main,split*step(.54,h.z))*weight*fade;
}
#endif
