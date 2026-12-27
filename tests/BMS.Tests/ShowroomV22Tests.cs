// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using BMS.App;
using BMS.Core;
using BMS.Geometry;

namespace BMS.Tests;

public class ShowroomV22Tests
{
    [Fact]
    public void GltfYUpMap_IsRightHandedAndKeepsOutwardWinding()
    {
        var mappedX = ModelAligner.YUpToZUp(Vector3.UnitX);
        var mappedY = ModelAligner.YUpToZUp(Vector3.UnitY);
        var mappedZ = ModelAligner.YUpToZUp(Vector3.UnitZ);
        var determinant = Vector3.Dot(mappedX, Vector3.Cross(mappedY, mappedZ));
        Assert.True(determinant > 0.99f, "Y-up conversion must be a rotation, determinant was " + determinant);
        Assert.Equal(1f, ModelAligner.AxisMapDeterminant(UpAxisPreference.YUp));

        var mesh = YUpCube();
        var before = SignedVolume(mesh);
        Assert.True(before > 0f);

        ModelAligner.Align([mesh], new ImportOptions
        {
            UpAxis = UpAxisPreference.YUp,
            Scale = ScalePreference.Meters,
            FlipX = false,
            GroundOnZ0 = true,
            AlignLengthToY = false,
            AimNarrowEndToNegativeY = false
        }, sourceIsGltf: true);

        Assert.True(SignedVolume(mesh) > 0f, "Loader winding became inside-out.");
        mesh.RecalculateBounds();
        Assert.True(MathF.Abs(mesh.Bounds.Min.Z) < 0.005f, "Aligned mesh min Z was " + mesh.Bounds.Min.Z);
        foreach (var face in mesh.Faces)
        {
            var normal = mesh.ComputeFaceNormal(face);
            var center = FaceCenter(mesh, face);
            Assert.True(Vector3.Dot(normal, center - mesh.Bounds.Center) > 0f);
        }
    }

    [Fact]
    public void LoadedCar_GroundsTireBottomsFlushWithTheFloor()
    {
        var project = new BmsProject();
        var tire = new SceneObject
        {
            Name = "WheelFL_Tire",
            Mesh = ZUpCube(0f, 0.6f),
            Transform = new ObjectTransform { Translation = new Vector3(0.8f, -1.2f, 0.7f) }
        };
        var body = new SceneObject
        {
            Name = "Body",
            Mesh = ZUpCube(0.9f, 1.8f),
            Transform = new ObjectTransform { Translation = new Vector3(0f, 0f, 0.9f) }
        };
        project.Objects.Add(body);
        project.Objects.Add(tire);
        project.WheelHubs.Add(new WheelHubMark { Corner = "FL", X = 0.8f, Y = -1.2f, Z = 1.0f });

        var drop = BlueprintHy3dPipeline.GroundProjectTires(project);
        Assert.True(drop > 0.5f);

        var minZ = float.PositiveInfinity;
        var world = SceneGraph.WorldMatrix(project, tire);
        foreach (var vertex in tire.Mesh.Vertices)
            minZ = MathF.Min(minZ, Vector3.Transform(vertex.Position, world).Z);
        Assert.True(MathF.Abs(minZ) < 0.005f, "Tire bottom was " + minZ);
        Assert.True(MathF.Abs(project.WheelHubs[0].Z - 0.3f) < 0.005f);
    }

    private static EditableMesh YUpCube()
    {
        // glTF Y-up cube sitting above the floor, outward CCW faces.
        var mesh = new EditableMesh();
        Vector3[] corners =
        [
            new(-0.4f, 0.4f, -0.6f), new(0.4f, 0.4f, -0.6f), new(0.4f, 0.4f, 0.6f), new(-0.4f, 0.4f, 0.6f),
            new(-0.4f, 1.2f, -0.6f), new(0.4f, 1.2f, -0.6f), new(0.4f, 1.2f, 0.6f), new(-0.4f, 1.2f, 0.6f)
        ];
        foreach (var corner in corners) mesh.AddVertex(corner);
        int[][] faces =
        [
            [0, 1, 2, 3],
            [4, 7, 6, 5],
            [0, 4, 5, 1],
            [1, 5, 6, 2],
            [2, 6, 7, 3],
            [3, 7, 4, 0]
        ];
        foreach (var face in faces) mesh.AddFace(face);
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh ZUpCube(float z0, float z1)
    {
        var mesh = new EditableMesh();
        mesh.AddVertex(new Vector3(-0.2f, -0.2f, z0));
        mesh.AddVertex(new Vector3(0.2f, -0.2f, z0));
        mesh.AddVertex(new Vector3(0.2f, 0.2f, z0));
        mesh.AddVertex(new Vector3(-0.2f, 0.2f, z0));
        mesh.AddVertex(new Vector3(-0.2f, -0.2f, z1));
        mesh.AddVertex(new Vector3(0.2f, -0.2f, z1));
        mesh.AddVertex(new Vector3(0.2f, 0.2f, z1));
        mesh.AddVertex(new Vector3(-0.2f, 0.2f, z1));
        mesh.AddFace(0, 3, 2, 1);
        mesh.AddFace(4, 5, 6, 7);
        mesh.RecalculateAll();
        return mesh;
    }

    private static float SignedVolume(EditableMesh mesh)
    {
        double volume = 0;
        foreach (var (a, b, c) in mesh.Triangulate())
        {
            var pa = mesh.Vertices[a].Position;
            var pb = mesh.Vertices[b].Position;
            var pc = mesh.Vertices[c].Position;
            volume += Vector3.Dot(pa, Vector3.Cross(pb, pc));
        }
        return (float)(volume / 6.0);
    }

    private static Vector3 FaceCenter(EditableMesh mesh, MeshFace face)
    {
        var sum = Vector3.Zero;
        foreach (var index in face.Indices)
            sum += mesh.Vertices[index].Position;
        return sum / face.Indices.Count;
    }
}
