using System.Collections.Generic;
using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        // All details are baked into the owning segment at construction time.
        // A chart on a profile lets the trim, print and eyes follow its curvature.
        private void Surface(int rgb, int cols, int rows, System.Func<float,float,Vector3> at,
            bool reverse = false)
        {
            if (!indices.TryGetValue(rgb,out var tris)) indices.Add(rgb,tris=new List<int>());
            int first = vertices.Count;
            for (int j=0;j<=rows;j++)
            for (int i=0;i<=cols;i++)
            {
                float u = i/(float)cols;
                vertices.Add(at(reverse ? 1-u : u,j/(float)rows));
                if (i==cols || j==rows) continue;
                int a=first+j*(cols+1)+i, b=a+cols+1;
                tris.Add(a); tris.Add(a+1); tris.Add(b);
                tris.Add(b); tris.Add(a+1); tris.Add(b+1);
            }
        }

        private static Vector4 Section(Vector4[] rings, float y)
        {
            for (int i=1;i<rings.Length;i++)
                if (rings[i].x>=y)
                    return Vector4.Lerp(rings[i-1],rings[i],Mathf.InverseLerp(rings[i-1].x,rings[i].x,y));
            return rings[rings.Length-1];
        }

        private static Vector3 Wrap(Vector4 r, float radians, float extra=0)
            => new Vector3((r.y+extra)*Mathf.Sin(radians),r.x,r.w+(r.z+extra)*Mathf.Cos(radians));

        // Curved laces are swept directly onto the shoe last.
        private void Lace(int rgb,Vector3 from,Vector3 through,Vector3 to,Vector3 outside,
            float halfWidth,float thickness)
        {
            Surface(rgb,10,4,(u,v)=>{
                var a=Vector3.Lerp(from,through,v);
                var b=Vector3.Lerp(through,to,v);
                var axis=(b-a).normalized;
                var normal=Vector3.ProjectOnPlane(outside,axis).normalized;
                var across=Vector3.Cross(axis,normal);
                float t=(u-.5f)*2*Mathf.PI;
                return Vector3.Lerp(a,b,v)+normal*(thickness*Mathf.Cos(t))+across*(halfWidth*Mathf.Sin(t));
            });
        }
    }
}
