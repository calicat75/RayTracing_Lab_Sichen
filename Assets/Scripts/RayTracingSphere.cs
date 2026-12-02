using System;
using UnityEngine;

[Serializable]
public class RayTracingSphere
{
    public Vector3 center = Vector3.zero;

    [Min(0.01f)]
    public float radius = 1f;

    public Color color = Color.white;

    [Range(0f, 1f)]
    public float albedo = 1f;

    [Range(0f, 1f)]
    public float specular = 0f;
}