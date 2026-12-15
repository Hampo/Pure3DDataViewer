using NetP3DLib.Numerics;
using NetP3DLib.P3D.Chunks;
using System.Numerics;

namespace CarPhysicsObjectGenerator.Helpers;

public static class PhysicsObjectGenerator
{
	public static PhysicsObjectChunk GeneratePhysicsObject(SkeletonChunk skeleton, CollisionObjectChunk collisionObject, bool BV = false)
	{
		var collisionVolume = collisionObject.GetFirstChunkOfType<CollisionVolumeChunk>()
			?? throw new InvalidDataException($"No Collision Volume found in {collisionObject}.");

		var hinged = skeleton.GetChunksOfType<SkeletonJointChunk>().Any(z => z.Name is "HoodRot" or "TrunkRot") && !BV;
		var physicsObject = new PhysicsObjectChunk(collisionObject.Name, 1, hinged ? "hardmetal" : "", skeleton.NumJoints, 0, 1);

		var joints = skeleton.GetChunksOfType<SkeletonJointChunk>();
		var allVolumes = CollectShapeVolumes(collisionVolume).ToList();

		if (allVolumes.Any(v => v.ObjectReferenceIndex >= joints.Count))
			throw new InvalidDataException($"A Volume references a joint index greater than the skeleton's joint count.");

		for (var jointIndex = 0; jointIndex < joints.Count; jointIndex++)
		{
			var joint = joints[jointIndex];

			var relevantVolumes = allVolumes
				.Where(v => v.ObjectReferenceIndex == jointIndex)
				.ToList();

			if (jointIndex != 0 && relevantVolumes.Count == 0)
				continue;

			var physicsJoint = new PhysicsJointChunk(jointIndex, 0, 0, 0, 0,
				PhysicsJointChunk.DegreeOfFreedom.Fixed_0D);

			if (hinged)
			{
				switch (joint.Name)
				{
					case "DoorDRot":
					case "DoorPRot":
					case "TrunkRot":
						physicsJoint.Stiffness = 0.8f;
						physicsJoint.MinAngle = 0.0f;
						physicsJoint.MaxAngle = 1.0f;
						physicsJoint.DegreesOfFreedom = PhysicsJointChunk.DegreeOfFreedom.Hinge_1D;
						break;
					case "HoodRot":
						physicsJoint.Stiffness = 0.5f;
						physicsJoint.MinAngle = 0.0f;
						physicsJoint.MaxAngle = 0.5f;
						physicsJoint.DegreesOfFreedom = PhysicsJointChunk.DegreeOfFreedom.Hinge_1D;
						break;
				}
			}

			var totalMass = relevantVolumes.Sum(CalculateVolumeMass);
			physicsJoint.Volume = totalMass;

			var centreOfMass = CalculatecentreOfMass(relevantVolumes);
			physicsJoint.Children.Add(new PhysicsVectorChunk(centreOfMass));
			physicsJoint.Children.Add(new PhysicsInertiaMatrixChunk(CalculateInertiaMatrix(relevantVolumes, centreOfMass, totalMass)));

			physicsObject.Children.Add(physicsJoint);
			physicsObject.Volume += physicsJoint.Volume;
		}

		return physicsObject;
	}

	private static bool HasShape(CollisionVolumeChunk v) =>
		v.GetFirstChunkOfType<CollisionSphereChunk>() is not null ||
		v.GetFirstChunkOfType<CollisionOrientedBoundingBoxChunk>() is not null ||
		v.GetFirstChunkOfType<CollisionCylinderChunk>() is not null;

	private static IEnumerable<CollisionVolumeChunk> CollectShapeVolumes(CollisionVolumeChunk parent)
	{
		foreach (var child in parent.GetChunksOfType<CollisionVolumeChunk>())
		{
			if (HasShape(child))
				yield return child;

			foreach (var nested in CollectShapeVolumes(child))
				yield return nested;
		}
	}

	private static Vector3 CalculatecentreOfMass(List<CollisionVolumeChunk> volumes)
	{
		var totalMass = 0f;
		var weightedSum = Vector3.Zero;

		foreach (var volume in volumes)
		{
			var mass = CalculateVolumeMass(volume);
			var centre = GetCollisionCentre(volume);

			totalMass += mass;
			weightedSum += centre * mass;
		}

		return totalMass > 0 ? weightedSum / totalMass : Vector3.Zero;
	}

	private static Vector3 GetCollisionCentre(CollisionVolumeChunk volume)
	{
		if (volume.GetFirstChunkOfType<CollisionSphereChunk>() is { } sphere)
		{
			var vectors = sphere.GetChunksOfType<CollisionVectorChunk>();
			if (vectors.Count != 1)
				throw new InvalidDataException("A Collision Sphere Chunk does not have the correct number of sub vectors.");

			return vectors[0].Vector;
		}

		if (volume.GetFirstChunkOfType<CollisionOrientedBoundingBoxChunk>() is { } obb)
		{
			var vectors = obb.GetChunksOfType<CollisionVectorChunk>();
			if (vectors.Count != 4)
				throw new InvalidDataException("A Collision Oriented Bounding Box Chunk does not have the correct number of sub vectors.");

			return vectors[0].Vector;
		}

		if (volume.GetFirstChunkOfType<CollisionCylinderChunk>() is { } cylinder)
		{
			var vectors = cylinder.GetChunksOfType<CollisionVectorChunk>();
			if (vectors.Count != 2)
				throw new InvalidDataException("A Collision Cylinder Chunk does not have the correct number of sub vectors.");

			return vectors[0].Vector;
		}

		throw new InvalidDataException($"Unsupported collision shape found in {volume}.");
	}

	private static float EffectiveHalfLength(CollisionCylinderChunk c) => c.FlatEnd ? c.HalfLength : c.HalfLength + 2f * c.Radius / 3f;

	private static float CalculateVolumeMass(CollisionVolumeChunk volume)
	{
		if (volume.GetFirstChunkOfType<CollisionSphereChunk>() is { } sphere)
			return 4f / 3f * MathF.PI * MathF.Pow(sphere.Radius, 3);

		if (volume.GetFirstChunkOfType<CollisionOrientedBoundingBoxChunk>() is { } obb)
			return 8f * obb.HalfExtents.X * obb.HalfExtents.Y * obb.HalfExtents.Z;

		if (volume.GetFirstChunkOfType<CollisionCylinderChunk>() is { } cylinder)
			return MathF.PI * MathF.Pow(cylinder.Radius, 2) * (EffectiveHalfLength(cylinder) * 2);

		throw new InvalidDataException($"Unsupported collision shape found in {volume}.");
	}

	private static SymmetricMatrix3x3 CalculateInertiaMatrix(List<CollisionVolumeChunk> volumes, Vector3 centreOfMass, float totalMass)
	{
		var inertiaMatrix = new float[3, 3];

		foreach (var volume in volumes)
		{
			var centre = GetCollisionCentre(volume);

			if (volume.GetFirstChunkOfType<CollisionOrientedBoundingBoxChunk>() is { } obb)
			{
				var ex = obb.HalfExtents.X * 2;
				var ey = obb.HalfExtents.Y * 2;
				var ez = obb.HalfExtents.Z * 2;
				const float massFactor = 1f / 12f;

				float[,] inertia =
				{
					{ massFactor * (ey * ey + ez * ez), 0, 0 },
					{ 0, massFactor * (ex * ex + ez * ez), 0 },
					{ 0, 0, massFactor * (ex * ex + ey * ey) }
				};

				var vectors = obb.GetChunksOfType<CollisionVectorChunk>();
				if (vectors.Count != 4)
					throw new InvalidDataException("A Collision Oriented Bounding Box Chunk does not have the correct number of sub vectors.");

				var matrixX = vectors[1].Vector;
				var matrixY = vectors[2].Vector;
				var matrixZ = vectors[3].Vector;

				float[,] rot =
				{
					{ matrixX.X, matrixX.Y, matrixX.Z },
					{ matrixY.X, matrixY.Y, matrixY.Z },
					{ matrixZ.X, matrixZ.Y, matrixZ.Z },
				};

				var rotT = Transpose(rot);
				var inertiaRotated = Multiply(Multiply(rotT, inertia), rot);

				AddInertia(inertiaMatrix, inertiaRotated, totalMass, centre - centreOfMass);
			}
			else if (volume.GetFirstChunkOfType<CollisionSphereChunk>() is { } sphere)
			{
				var radius = sphere.Radius;
				const float massFactor = 2f / 5f;

				var inertiaValue = massFactor * radius * radius;

				var localMatrix = new float[3, 3]
				{
					{ inertiaValue, 0, 0 },
					{ 0, inertiaValue, 0 },
					{ 0, 0, inertiaValue }
				};

				AddInertia(inertiaMatrix, localMatrix, totalMass, centre - centreOfMass);
			}
			else if (volume.GetFirstChunkOfType<CollisionCylinderChunk>() is { } cylinder)
			{
				var radius = cylinder.Radius;
				var halfLength = EffectiveHalfLength(cylinder);

				var vectors = cylinder.GetChunksOfType<CollisionVectorChunk>();
				if (vectors.Count != 2)
					throw new InvalidDataException("A Collision Cylinder Chunk does not have the correct number of sub vectors.");

				var direction = Vector3.Normalize(vectors[1].Vector);

				var inertiaParallel = 1f / 2f * radius * radius;

				var inertiaPerpendicular = 1f / 12f * (3 * radius * radius + 4 * halfLength * halfLength);

				var axis = new float[]
				{
					direction.X,
					direction.Y,
					direction.Z
				};

				var localMatrix = new float[3, 3];

				for (var i = 0; i < 3; i++)
				{
					for (var j = 0; j < 3; j++)
					{
						localMatrix[i, j] =
							(i == j ? inertiaPerpendicular : 0f) +
							(inertiaParallel - inertiaPerpendicular) * axis[i] * axis[j];
					}
				}

				AddInertia(inertiaMatrix, localMatrix, totalMass, centre - centreOfMass);
			}
		}

		return new SymmetricMatrix3x3(
			inertiaMatrix[0, 0], inertiaMatrix[0, 1], inertiaMatrix[0, 2],
			inertiaMatrix[1, 1], inertiaMatrix[1, 2],
			inertiaMatrix[2, 2]);
	}

	private static void AddInertia(float[,] inertiaMatrix, float[,] localMatrix, float mass, Vector3 centre)
	{
		var x = centre.X;
		var y = centre.Y;
		var z = centre.Z;

		var distanceSquared = Vector3.Dot(centre, centre);

		inertiaMatrix[0, 0] += mass * (localMatrix[0, 0] + distanceSquared - x * x);
		inertiaMatrix[0, 1] += mass * (localMatrix[0, 1] - x * y);
		inertiaMatrix[0, 2] += mass * (localMatrix[0, 2] - x * z);

		inertiaMatrix[1, 1] += mass * (localMatrix[1, 1] + distanceSquared - y * y);
		inertiaMatrix[1, 2] += mass * (localMatrix[1, 2] - y * z);

		inertiaMatrix[2, 2] += mass * (localMatrix[2, 2] + distanceSquared - z * z);
	}

	private static float[,] Transpose(float[,] matrix)
	{
		var rows = matrix.GetLength(0);
		var cols = matrix.GetLength(1);
		var result = new float[cols, rows];

		for (var i = 0; i < rows; i++)
		{
			for (var j = 0; j < cols; j++)
			{
				result[j, i] = matrix[i, j];
			}
		}

		return result;
	}

	private static float[,] Multiply(float[,] a, float[,] b)
	{
		var aRows = a.GetLength(0);
		var aCols = a.GetLength(1);
		var bCols = b.GetLength(1);

		var result = new float[aRows, bCols];

		for (var i = 0; i < aRows; i++)
		{
			for (var j = 0; j < bCols; j++)
			{
				result[i, j] = 0;
				for (var k = 0; k < aCols; k++)
				{
					result[i, j] += a[i, k] * b[k, j];
				}
			}
		}

		return result;
	}
}
