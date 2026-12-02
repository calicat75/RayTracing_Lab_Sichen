using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

[RequireComponent(typeof(Camera))]
public class RayTracingMaster : MonoBehaviour
{
    [Header("Wireframe")]
    public bool showWireframe = true;

    [Range(0.001f, 0.1f)]
    public float wireframeWidth = 0.025f;

    public Color wireframeColor = Color.black;

    [Header("Shader")]
    public ComputeShader rayTracingShader;

    [Header("Environment")]
    public Cubemap skyboxCubemap;

    [Header("Spheres")]
    public RayTracingSphere[] spheres;

    [Header("Lighting")]
    public Vector3 lightDirection =
        new Vector3(-0.5f, -1f, -0.5f);

    public Color lightColor = Color.white;

    [Range(0f, 5f)]
    public float lightIntensity = 1.5f;

    [Range(0f, 1f)]
    public float ambient = 0.15f;

    [Header("Reflections")]
    [Range(1, 8)]
    public int maxBounces = 3;

    private Camera sceneCamera;

    private RenderTexture target;

    private Cubemap fallbackSkybox;

    private ComputeBuffer sphereBuffer;
    private ComputeBuffer triangleBuffer;

    private int kernel;

    private const int ThreadGroupSize = 8;

    private void CreateFallbackSkybox()
    {
        fallbackSkybox = new Cubemap(
            1,
            TextureFormat.RGBA32,
            false
        );

        Color[] pixels = { Color.black };

        fallbackSkybox.SetPixels(pixels, CubemapFace.PositiveX);
        fallbackSkybox.SetPixels(pixels, CubemapFace.NegativeX);

        fallbackSkybox.SetPixels(pixels, CubemapFace.PositiveY);
        fallbackSkybox.SetPixels(pixels, CubemapFace.NegativeY);

        fallbackSkybox.SetPixels(pixels, CubemapFace.PositiveZ);
        fallbackSkybox.SetPixels(pixels, CubemapFace.NegativeZ);

        fallbackSkybox.Apply();
    }
    private struct SphereData
    {
        public Vector4 centerRadius;
        public Vector4 colorAlbedo;
        public Vector4 specularData;
    }

    private struct TriangleData
    {
        public Vector4 a;
        public Vector4 b;
        public Vector4 c;
        public Vector4 albedo;
    }

    private void OnEnable()
    {
        sceneCamera = GetComponent<Camera>();

        if (rayTracingShader == null)
        {
            Debug.LogError(
                "Ray Tracing Shader is not assigned!"
            );

            enabled = false;
            return;
        }

        kernel = rayTracingShader.FindKernel("CSMain");

        if (spheres == null || spheres.Length == 0)
        {
            spheres = new RayTracingSphere[]
            {
                new RayTracingSphere
                {
                    center = new Vector3(-1.5f, 0f, 2f),
                    radius = 1f,
                    color = Color.red,
                    albedo = 1f,
                    specular = 0f
                },

                new RayTracingSphere
                {
                    center = new Vector3(0f, 0f, 2f),
                    radius = 1f,
                    color = Color.green,
                    albedo = 1f,
                    specular = 0f
                },

                new RayTracingSphere
                {
                    center = new Vector3(1.5f, 0f, 2f),
                    radius = 1f,
                    color = Color.blue,
                    albedo = 1f,
                    specular = 0f
                }
            };
        }
        else
        {
            spheres[0].color = Color.red;
            spheres[1].color = Color.green;
            spheres[2].color = Color.blue;
        }

        CreateFallbackSkybox();

        CreateBuffers();
    }

    private void CreateBuffers()
    {
        ReleaseBuffers();

        SphereData[] sphereData =
            new SphereData[spheres.Length];

        for (int i = 0; i < spheres.Length; i++)
        {
            RayTracingSphere sphere = spheres[i];

            sphereData[i] = new SphereData
            {
                centerRadius = new Vector4(
                    sphere.center.x,
                    sphere.center.y,
                    sphere.center.z,
                    sphere.radius
                ),

                colorAlbedo = new Vector4(
                    sphere.color.r,
                    sphere.color.g,
                    sphere.color.b,
                    sphere.albedo
                ),

                specularData = new Vector4(
                    sphere.specular,
                    0, 0, 0
                )
            };
        }

        sphereBuffer = new ComputeBuffer(
            Mathf.Max(1, sphereData.Length),
            48
        );

        if (sphereData.Length > 0)
        {
            sphereBuffer.SetData(sphereData);
        }
        TriangleData[] triangles = BuildTriangles();

        TriangleCount = triangles.Length;

        int triangleStride =
            System.Runtime.InteropServices.Marshal.SizeOf<TriangleData>();

        triangleBuffer = new ComputeBuffer(
            Mathf.Max(1, triangles.Length),
            64
        );

        if (triangles.Length > 0)
        {
            triangleBuffer.SetData(triangles);
        }
        Debug.Log("Spheres array length: " + spheres.Length);
        Debug.Log("Triangles count: " + TriangleCount);

        Debug.Log("Sphere buffer: " +
                  (sphereBuffer != null ? sphereBuffer.count.ToString() : "NULL"));

        Debug.Log("Triangle buffer: " +
                  (triangleBuffer != null ? triangleBuffer.count.ToString() : "NULL"));

        Debug.Log("Sphere buffer stride: " +
                  (sphereBuffer != null ? sphereBuffer.stride.ToString() : "NULL"));

        Debug.Log("Triangle buffer stride: " +
                  (triangleBuffer != null ? triangleBuffer.stride.ToString() : "NULL"));
    }

    private TriangleData[] BuildTriangles()
    {
        List<TriangleData> result =
            new List<TriangleData>();

        MeshFilter[] filters =
            FindObjectsByType<MeshFilter>(
                FindObjectsSortMode.None
            );

        foreach (MeshFilter filter in filters)
        {
            if (!filter.gameObject.activeInHierarchy)
                continue;

            Mesh mesh = filter.sharedMesh;

            if (mesh == null || !mesh.isReadable)
                continue;

            MeshRenderer renderer =
                filter.GetComponent<MeshRenderer>();

            if (renderer == null || !renderer.enabled)
                continue;

            Color objectColor = Color.white;

            if (renderer.sharedMaterial != null &&
                renderer.sharedMaterial.HasProperty("_Color"))
            {
                objectColor =
                    renderer.sharedMaterial.color;
            }

            Vector3[] vertices = mesh.vertices;
            int[] indices = mesh.triangles;

            for (int i = 0; i < indices.Length; i += 3)
            {
                Vector3 a =
                    filter.transform.TransformPoint(
                        vertices[indices[i]]
                    );

                Vector3 b =
                    filter.transform.TransformPoint(
                        vertices[indices[i + 1]]
                    );

                Vector3 c =
                    filter.transform.TransformPoint(
                        vertices[indices[i + 2]]
                    );

                result.Add(new TriangleData
                {
                    a = new Vector4(a.x, a.y, a.z, 1),
                    b = new Vector4(b.x, b.y, b.z, 1),
                    c = new Vector4(c.x, c.y, c.z, 1),

                    albedo = new Vector4(
                        objectColor.r,
                        objectColor.g,
                        objectColor.b,
                        0.8f
                    )
                });
            }
        }

        return result.ToArray();
    }

    private void InitRenderTexture()
    {
        if (target != null &&
            target.width == Screen.width &&
            target.height == Screen.height)
        {
            return;
        }

        ReleaseRenderTexture();

        target = new RenderTexture(
            Screen.width,
            Screen.height,
            0,
            RenderTextureFormat.ARGBFloat
        );

        target.enableRandomWrite = true;
        target.filterMode = FilterMode.Point;
        target.Create();
    }

    private void SetShaderParameters()
    {
        rayTracingShader.SetInt(
    "_ShowWireframe",
    showWireframe ? 1 : 0
);

        rayTracingShader.SetFloat(
            "_WireframeWidth",
            wireframeWidth
        );

        rayTracingShader.SetVector(
            "_WireframeColor",
            new Vector4(
                wireframeColor.r,
                wireframeColor.g,
                wireframeColor.b,
                1
            )
        );

        Transform cameraTransform =
            sceneCamera.transform;

        rayTracingShader.SetVector(
            "_CameraPosition",
            cameraTransform.position
        );

        rayTracingShader.SetVector(
            "_CameraForward",
            cameraTransform.forward
        );

        rayTracingShader.SetVector(
            "_CameraRight",
            cameraTransform.right
        );

        rayTracingShader.SetVector(
            "_CameraUp",
            cameraTransform.up
        );

        float tanHalfFov = Mathf.Tan(
            sceneCamera.fieldOfView *
            0.5f *
            Mathf.Deg2Rad
        );

        rayTracingShader.SetFloat(
            "_TanHalfFov",
            tanHalfFov
        );

        rayTracingShader.SetFloat(
            "_Aspect",
            (float)Screen.width / Screen.height
        );

        rayTracingShader.SetVector(
            "_LightDirection",
            lightDirection.normalized
        );

        rayTracingShader.SetVector(
            "_LightColor",
            new Vector4(
                lightColor.r,
                lightColor.g,
                lightColor.b,
                1
            )
        );

        rayTracingShader.SetFloat(
            "_LightIntensity",
            lightIntensity
        );

        rayTracingShader.SetFloat(
            "_Ambient",
            ambient
        );

        rayTracingShader.SetInt(
            "_MaxBounces",
            maxBounces
        );

        rayTracingShader.SetInt(
            "_SphereCount",
            spheres.Length
        );

        rayTracingShader.SetInt(
            "_TriangleCount",
            TriangleCount
        );

        rayTracingShader.SetInt(
            "_HasSkybox",
            skyboxCubemap != null ? 1 : 0
        );

        rayTracingShader.SetTexture(
            kernel,
            "_SkyboxTexture",
            skyboxCubemap != null
                ? skyboxCubemap
                : fallbackSkybox
        );

        rayTracingShader.SetBuffer(
            kernel,
            "_Spheres",
            sphereBuffer
        );

        rayTracingShader.SetBuffer(
            kernel,
            "_Triangles",
            triangleBuffer
        );

        rayTracingShader.SetTexture(
            kernel,
            "Result",
            target
        );
    }

    private int GetTriangleCount()
    {
        return triangleBuffer.count > 0 ?
            TriangleCount : 0;
    }

    private int TriangleCount;

    private void OnRenderImage(
        RenderTexture source,
        RenderTexture destination
    )
    {
        if (rayTracingShader == null ||
            sphereBuffer == null ||
            triangleBuffer == null)
        {
            Graphics.Blit(source, destination);
            return;
        }

        InitRenderTexture();

        SetShaderParameters();

        int groupsX = Mathf.CeilToInt(
            Screen.width / (float)ThreadGroupSize
        );

        int groupsY = Mathf.CeilToInt(
            Screen.height / (float)ThreadGroupSize
        );

        rayTracingShader.Dispatch(
            kernel,
            groupsX,
            groupsY,
            1
        );

        Graphics.Blit(target, destination);
    }

    private void ReleaseBuffers()
    {
        if (sphereBuffer != null)
        {
            sphereBuffer.Release();
            sphereBuffer = null;
        }

        if (triangleBuffer != null)
        {
            triangleBuffer.Release();
            triangleBuffer = null;
        }
    }

    private void ReleaseRenderTexture()
    {
        if (target != null)
        {
            target.Release();
            Destroy(target);
            target = null;
        }
    }

    private void OnDisable()
    {
        ReleaseBuffers();
        ReleaseRenderTexture();

        if (fallbackSkybox != null)
        {
            Destroy(fallbackSkybox);
            fallbackSkybox = null;
        }
    }
}