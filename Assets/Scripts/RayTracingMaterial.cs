using System;
using UnityEngine;

[Serializable]
public class RayTracingMaterial
{
    public Color albedo = Color.white;

    [Range(0f, 1f)]
    public float specular = 0f;
}