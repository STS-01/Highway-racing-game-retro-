using System.Collections.Generic;
using UnityEngine;

// Original angular, hand-cut manga-impact lettering for the race sequence.
// Each letter is drawn from its own polygons, with a heavy ink outline and
// a small offset shadow. No external font, logo, or copied illustration.
public static class RaceBannerArt
{
    const int Oversample=2, Pad=16;
    const float Shear=.22f;
    sealed class Glyph
    {
        public float width;
        public float[][] contours;
        public Glyph(float width,params float[][] contours) { this.width=width; this.contours=contours; }
    }
    static Glyph G(float width,params float[][] contours) => new Glyph(width,contours);
    static Glyph Get(char c)
    {
        switch(c)
        {
            case '1': return G(60,new float[]{3,18,33,0,58,0,58,100,30,100,30,33,3,46});
            case '2': return G(70,new float[]{0,12,12,0,58,0,70,12,70,42,29,76,70,76,70,100,0,100,0,76,44,38,44,24,25,24,25,36,0,36});
            case '3': return G(70,new float[]{0,0,56,0,70,13,70,41,57,49,70,60,70,86,56,100,0,100,0,76,43,76,43,62,19,62,19,39,43,39,43,24,0,24});
            case 'S': return G(70,new float[]{13,0,70,0,70,24,26,24,26,38,57,38,70,51,70,87,56,100,0,100,0,76,44,76,44,62,13,62,0,49,0,13});
            case 'T': return G(74,new float[]{0,0,74,0,71,25,49,25,49,100,23,100,23,25,0,25});
            case 'A': return G(76,new float[]{0,100,20,0,57,0,76,100,50,100,46,75,29,75,25,100},new float[]{33,53,42,53,38,23});
            case 'R': return G(75,new float[]{0,0,60,0,72,12,72,47,57,60,75,100,46,100,28,61,26,61,26,100,0,100},new float[]{26,23,45,23,47,26,47,38,44,41,26,41});
            case 'F': return G(65,new float[]{0,0,65,0,65,24,26,24,26,39,57,39,57,63,26,63,26,100,0,100});
            case 'I': return G(32,new float[]{2,0,29,0,29,100,2,100});
            case 'N': return G(76,new float[]{0,0,24,0,50,50,50,0,76,0,76,100,51,100,26,50,26,100,0,100});
            case 'H': return G(73,new float[]{0,0,26,0,26,37,47,37,47,0,73,0,73,100,47,100,47,63,26,63,26,100,0,100});
            case 'E': return G(66,new float[]{0,0,66,0,66,23,26,23,26,38,58,38,58,61,26,61,26,76,66,76,66,100,0,100});
            default: return G(40,new float[]{0,0,40,0,40,100,0,100},new float[]{10,10,30,10,30,90,10,90});
        }
    }

    static bool Inside(Vector2 p,Vector2[] polygon)
    {
        bool hit=false;
        for(int i=0,j=polygon.Length-1;i<polygon.Length;j=i++)
        {
            Vector2 a=polygon[i],b=polygon[j];
            if((a.y>p.y)!=(b.y>p.y) && p.x<(b.x-a.x)*(p.y-a.y)/(b.y-a.y)+a.x)
                hit=!hit;
        }
        return hit;
    }

    public static Texture2D Build(string word,Color accent)
    {
        var glyphs=new List<Glyph>();
        float span=0;
        foreach(char c in word) { Glyph glyph=Get(c); glyphs.Add(glyph); span+=glyph.width+8; }
        span-=8;
        int width=Mathf.CeilToInt((span+100*Shear+Pad*2)*Oversample);
        int height=(100+Pad*2+8)*Oversample;
        int[] distance=new int[width*height];
        const int Far=10000;
        for(int i=0;i<distance.Length;i++) distance[i]=Far;
        float xOffset=Pad;
        for(int k=0;k<glyphs.Count;k++)
        {
            Glyph glyph=glyphs[k];
            var polygons=new List<Vector2[]>();
            Vector2 min=new Vector2(width,height),max=Vector2.zero;
            // Slight alternate baseline and edge slant: angular, energetic
            // lettering without interfering with the recognizable shapes.
            float yShift=k%2==0 ? 0 : 3;
            float edgeSlant=k%2==0 ? -.033f : .022f;
            foreach(float[] contour in glyph.contours)
            {
                var points=new Vector2[contour.Length/2];
                for(int i=0;i<points.Length;i++)
                {
                    float x=contour[2*i],y=contour[2*i+1];
                    points[i]=new Vector2((xOffset+x+(100-y)*Shear)*Oversample,
                        (Pad+4+yShift+y+(x-glyph.width*.5f)*edgeSlant)*Oversample);
                    min=Vector2.Min(min,points[i]); max=Vector2.Max(max,points[i]);
                }
                polygons.Add(points);
            }
            int x0=Mathf.Clamp(Mathf.FloorToInt(min.x),0,width-1),x1=Mathf.Clamp(Mathf.CeilToInt(max.x),0,width-1);
            int y0=Mathf.Clamp(Mathf.FloorToInt(min.y),0,height-1),y1=Mathf.Clamp(Mathf.CeilToInt(max.y),0,height-1);
            for(int y=y0;y<=y1;y++)
            for(int x=x0;x<=x1;x++)
            {
                bool inside=false;
                foreach(Vector2[] polygon in polygons) if(Inside(new Vector2(x+.5f,y+.5f),polygon)) inside=!inside;
                if(inside) distance[y*width+x]=0;
            }
            xOffset+=glyph.width+8;
        }
        // Two chamfer passes give a geometric ink outline, also around the
        // counters. Work at 2x so the scaled HUD edges remain antialiased.
        for(int y=0;y<height;y++)
        for(int x=0;x<width;x++)
        {
            int i=y*width+x,d=distance[i];
            if(x>0) d=Mathf.Min(d,distance[i-1]+3);
            if(y>0)
            {
                d=Mathf.Min(d,distance[i-width]+3);
                if(x>0) d=Mathf.Min(d,distance[i-width-1]+4);
                if(x<width-1) d=Mathf.Min(d,distance[i-width+1]+4);
            }
            distance[i]=d;
        }
        for(int y=height-1;y>=0;y--)
        for(int x=width-1;x>=0;x--)
        {
            int i=y*width+x,d=distance[i];
            if(x<width-1) d=Mathf.Min(d,distance[i+1]+3);
            if(y<height-1)
            {
                d=Mathf.Min(d,distance[i+width]+3);
                if(x>0) d=Mathf.Min(d,distance[i+width-1]+4);
                if(x<width-1) d=Mathf.Min(d,distance[i+width+1]+4);
            }
            distance[i]=d;
        }
        int ink=5*Oversample*3, rim=7*Oversample*3;
        Color32 fill=Color.Lerp(accent,Color.white,.32f);
        Color32 dark=new Color32(13,13,18,255), outer=new Color32(248,244,232,255);
        Color32 shadow=new Color32(0,0,0,190), clear=new Color32(0,0,0,0);
        var pixels=new Color32[width*height];
        for(int y=0;y<height;y++)
        for(int x=0;x<width;x++)
        {
            int d=distance[y*width+x];
            Color32 color=clear;
            int sx=x-4*Oversample,sy=y-5*Oversample;
            if(sx>=0 && sy>=0 && distance[sy*width+sx]<=rim) color=shadow;
            if(d<=rim) color=outer;
            if(d<=ink) color=dark;
            if(d==0) color=fill;
            pixels[(height-1-y)*width+x]=color;
        }
        var texture=new Texture2D(width,height,TextureFormat.RGBA32,false);
        texture.name="Manga race banner "+word;
        texture.SetPixels32(pixels);texture.Apply(false,true);
        texture.filterMode=FilterMode.Bilinear; texture.wrapMode=TextureWrapMode.Clamp;
        return texture;
    }
}
