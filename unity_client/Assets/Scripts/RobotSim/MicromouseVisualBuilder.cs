using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ethan.CQSeven.RobotSim
{
    /// <summary>
    /// Builds an authentic, collider-free 3D competition Micromouse (电脑鼠 / 机器鼠) model at runtime:
    /// - Tapered matte carbon-black PCB chassis with gold ENIG edge traces & vacuum suction skirt
    /// - Differential drive rubber tires, CNC gold spoked rims (animated), coreless DC motors & ball casters
    /// - Diamond-mounted STM32 MCU, 2S LiPo pack, 4 angled front IR wall sensors & rear LED status bar
    /// - Top-mounted Hokuyo URG-04LX spinning LiDAR turret (aligned with y = 0.35m laser plane)
    /// - Signature cyber-mouse radar ears & spring whip antenna tail
    /// </summary>
    public sealed class MicromouseVisualBuilder : IDisposable
    {
        private const float WheelRadius = 0.112f;

        private readonly List<Material> _materials = new List<Material>(16);
        private GameObject _root;
        private Transform _leftWheelPivot;
        private Transform _rightWheelPivot;
        private Transform _lidarRotorPivot;
        private Material _statusLedMaterial;

        private float _leftWheelPitch;
        private float _rightWheelPitch;
        private float _rotorYaw;

        public void BuildUnder(Transform robotTransform)
        {
            Dispose();
            if (robotTransform == null)
                return;

            // Hide legacy white capsule & cube placeholders from Main.unity without modifying the scene file
            var existingRenderers = robotTransform.GetComponentsInChildren<MeshRenderer>(true);
            for (var i = 0; i < existingRenderers.Length; i++)
            {
                var mr = existingRenderers[i];
                if (mr != null && mr.gameObject != robotTransform.gameObject &&
                    mr.name.IndexOf("visual only", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    mr.enabled = false;
                }
            }

            _root = new GameObject("MicromouseVisualRig");
            _root.transform.SetParent(robotTransform, false);
            _root.transform.localPosition = Vector3.zero;
            _root.transform.localRotation = Quaternion.identity;

            // Shared PBR & Emissive Materials
            var matPcbDark = NewMaterial("MM_PCB_Dark", new Color(0.07f, 0.10f, 0.13f, 1f), 0.38f, 0.15f);
            var matGoldTrace = NewMaterial("MM_Gold_ENIG", new Color(0.95f, 0.74f, 0.22f, 1f), 0.78f, 0.85f);
            var matCarbon = NewMaterial("MM_Carbon", new Color(0.13f, 0.15f, 0.19f, 1f), 0.45f, 0.35f);
            var matGunmetal = NewMaterial("MM_Gunmetal", new Color(0.24f, 0.28f, 0.34f, 1f), 0.62f, 0.75f);
            var matSilver = NewMaterial("MM_Silver", new Color(0.76f, 0.80f, 0.86f, 1f), 0.75f, 0.90f);
            var matRubberTire = NewMaterial("MM_RubberTire", new Color(0.09f, 0.10f, 0.12f, 1f), 0.12f, 0.0f);
            var matChipBlack = NewMaterial("MM_IC_Chip", new Color(0.05f, 0.06f, 0.08f, 1f), 0.28f, 0.10f);
            var matBatteryBlue = NewMaterial("MM_Battery", new Color(0.10f, 0.28f, 0.56f, 1f), 0.52f, 0.20f);
            var matHokuyoOrange = NewMaterial("MM_HokuyoCap", new Color(0.96f, 0.44f, 0.12f, 1f), 0.58f, 0.25f);
            var matOpticalGlass = NewMaterial("MM_OpticalWindow", new Color(0.05f, 0.18f, 0.26f, 1f), 0.92f, 0.40f);
            var matEyeCyan = NewEmissiveMaterial("MM_CyanGlow", new Color(0.22f, 0.91f, 1.00f, 1f), 1.35f);
            _statusLedMaterial = NewEmissiveMaterial("MM_StatusLED", new Color(0.22f, 0.91f, 1.00f, 1f), 1.40f);

            var rootT = _root.transform;

            // ==================== 1. CHASSIS & TAPERED NOSE PCB ====================
            // Vacuum suction skirt underneath
            Part(rootT, "SuctionSkirt", PrimitiveType.Cylinder,
                new Vector3(0f, 0.042f, -0.02f), Vector3.zero, new Vector3(0.30f, 0.022f, 0.30f), matRubberTire);

            // Front & rear low-friction PTFE ball casters
            Part(rootT, "FrontBallCaster", PrimitiveType.Sphere,
                new Vector3(0f, 0.028f, 0.23f), Vector3.zero, new Vector3(0.048f, 0.048f, 0.048f), matSilver);
            Part(rootT, "RearBallCaster", PrimitiveType.Sphere,
                new Vector3(0f, 0.028f, -0.22f), Vector3.zero, new Vector3(0.048f, 0.048f, 0.048f), matSilver);

            // Main rectangular PCB deck
            Part(rootT, "PCB_MainDeck", PrimitiveType.Cube,
                new Vector3(0f, 0.080f, -0.05f), Vector3.zero, new Vector3(0.38f, 0.020f, 0.36f), matPcbDark);

            // Tapered Micromouse wedge snout (center spine + angled left/right wings + rounded tip)
            Part(rootT, "PCB_NoseSpine", PrimitiveType.Cube,
                new Vector3(0f, 0.080f, 0.18f), Vector3.zero, new Vector3(0.18f, 0.020f, 0.18f), matPcbDark);
            Part(rootT, "PCB_NoseWingL", PrimitiveType.Cube,
                new Vector3(-0.095f, 0.080f, 0.165f), new Vector3(0f, 34f, 0f), new Vector3(0.15f, 0.019f, 0.19f), matPcbDark);
            Part(rootT, "PCB_NoseWingR", PrimitiveType.Cube,
                new Vector3(0.095f, 0.080f, 0.165f), new Vector3(0f, -34f, 0f), new Vector3(0.15f, 0.019f, 0.19f), matPcbDark);
            Part(rootT, "PCB_NoseTip", PrimitiveType.Cylinder,
                new Vector3(0f, 0.080f, 0.245f), Vector3.zero, new Vector3(0.16f, 0.010f, 0.14f), matPcbDark);

            // Gold ENIG edge traces & nose chevron
            Part(rootT, "GoldTrace_EdgeL", PrimitiveType.Cube,
                new Vector3(-0.186f, 0.091f, -0.05f), Vector3.zero, new Vector3(0.010f, 0.004f, 0.34f), matGoldTrace);
            Part(rootT, "GoldTrace_EdgeR", PrimitiveType.Cube,
                new Vector3(0.186f, 0.091f, -0.05f), Vector3.zero, new Vector3(0.010f, 0.004f, 0.34f), matGoldTrace);
            Part(rootT, "GoldTrace_NoseL", PrimitiveType.Cube,
                new Vector3(-0.115f, 0.091f, 0.195f), new Vector3(0f, 34f, 0f), new Vector3(0.010f, 0.004f, 0.18f), matGoldTrace);
            Part(rootT, "GoldTrace_NoseR", PrimitiveType.Cube,
                new Vector3(0.115f, 0.091f, 0.195f), new Vector3(0f, -34f, 0f), new Vector3(0.010f, 0.004f, 0.18f), matGoldTrace);

            // ==================== 2. DIFFERENTIAL WHEELS & CORELESS MOTORS ====================
            _leftWheelPivot = BuildWheelAssembly(rootT, "LeftWheelPivot", -0.228f, matRubberTire, matGoldTrace, matCarbon, matSilver);
            _rightWheelPivot = BuildWheelAssembly(rootT, "RightWheelPivot", 0.228f, matRubberTire, matGoldTrace, matCarbon, matSilver);

            // Dual coreless motor cans & brass pinion gearboxes
            Part(rootT, "MotorCan_L", PrimitiveType.Cylinder,
                new Vector3(-0.115f, 0.118f, -0.03f), new Vector3(0f, 0f, 90f), new Vector3(0.068f, 0.055f, 0.068f), matGunmetal);
            Part(rootT, "MotorCan_R", PrimitiveType.Cylinder,
                new Vector3(0.115f, 0.118f, -0.03f), new Vector3(0f, 0f, 90f), new Vector3(0.068f, 0.055f, 0.068f), matGunmetal);
            Part(rootT, "Gearbox_L", PrimitiveType.Cube,
                new Vector3(-0.178f, 0.115f, -0.03f), Vector3.zero, new Vector3(0.022f, 0.054f, 0.062f), matGoldTrace);
            Part(rootT, "Gearbox_R", PrimitiveType.Cube,
                new Vector3(0.178f, 0.115f, -0.03f), Vector3.zero, new Vector3(0.022f, 0.054f, 0.062f), matGoldTrace);

            // ==================== 3. ONBOARD MCU, SENSORS, BATTERY & STATUS LEDS ====================
            // Diamond-mounted STM32 main microcontroller on front PCB
            Part(rootT, "MCU_Substrate", PrimitiveType.Cube,
                new Vector3(0f, 0.096f, 0.135f), new Vector3(0f, 45f, 0f), new Vector3(0.088f, 0.012f, 0.088f), matSilver);
            Part(rootT, "MCU_Package", PrimitiveType.Cube,
                new Vector3(0f, 0.100f, 0.135f), new Vector3(0f, 45f, 0f), new Vector3(0.074f, 0.014f, 0.074f), matChipBlack);

            // 4 Classic angled front IR/ToF wall sensors + glowing cyan optical lenses ("mouse eyes & whiskers")
            BuildIrSensor(rootT, "IR_OuterL", new Vector3(-0.138f, 0.104f, 0.172f), -48f, matChipBlack, matEyeCyan);
            BuildIrSensor(rootT, "IR_InnerL", new Vector3(-0.052f, 0.104f, 0.268f), -14f, matChipBlack, matEyeCyan);
            BuildIrSensor(rootT, "IR_InnerR", new Vector3(0.052f, 0.104f, 0.268f), 14f, matChipBlack, matEyeCyan);
            BuildIrSensor(rootT, "IR_OuterR", PrimitiveType.Cube != 0 ? new Vector3(0.138f, 0.104f, 0.172f) : Vector3.zero, 48f, matChipBlack, matEyeCyan);

            // Rear 2S LiPo battery pack with aluminum tie-down strap
            Part(rootT, "LiPo_Battery", PrimitiveType.Cube,
                new Vector3(0f, 0.122f, -0.165f), Vector3.zero, new Vector3(0.21f, 0.058f, 0.105f), matBatteryBlue);
            Part(rootT, "Battery_Strap", PrimitiveType.Cube,
                new Vector3(0f, 0.124f, -0.165f), Vector3.zero, new Vector3(0.028f, 0.062f, 0.110f), matSilver);

            // Rear & top mission status LED bar (cyan -> amber when carrying -> emerald when delivered)
            Part(rootT, "RearStatusLedBar", PrimitiveType.Cube,
                new Vector3(0f, 0.106f, -0.228f), Vector3.zero, new Vector3(0.24f, 0.016f, 0.016f), _statusLedMaterial);

            // ==================== 4. HOKUYO URG-04LX LIDAR TURRET (y = 0.35m LASER PLANE) ====================
            // 4 CNC aluminum standoffs supporting the upper sensor deck
            float[] sx = { -0.075f, 0.075f, -0.075f, 0.075f };
            float[] sz = { 0.045f, 0.045f, -0.085f, -0.085f };
            for (var s = 0; s < 4; s++)
            {
                Part(rootT, "Standoff_" + s, PrimitiveType.Cylinder,
                    new Vector3(sx[s], 0.145f, sz[s]), Vector3.zero, new Vector3(0.018f, 0.055f, 0.018f), matSilver);
            }

            // Upper sensor bridge plate
            Part(rootT, "UpperDeckPlate", PrimitiveType.Cube,
                new Vector3(0f, 0.200f, -0.02f), Vector3.zero, new Vector3(0.21f, 0.014f, 0.19f), matCarbon);

            // LiDAR lower housing
            Part(rootT, "Lidar_BaseHousing", PrimitiveType.Cylinder,
                new Vector3(0f, 0.252f, -0.02f), Vector3.zero, new Vector3(0.185f, 0.042f, 0.185f), matGunmetal);

            // Optical window centered around y = 0.335m..0.350m (exact origin height of LidarSimulator rays)
            Part(rootT, "Lidar_OpticalWindow", PrimitiveType.Cylinder,
                new Vector3(0f, 0.324f, -0.02f), Vector3.zero, new Vector3(0.166f, 0.030f, 0.166f), matOpticalGlass);

            // Spinning internal laser mirror rotor
            var rotorGo = new GameObject("LidarMirrorRotor");
            rotorGo.transform.SetParent(rootT, false);
            rotorGo.transform.localPosition = new Vector3(0f, 0.332f, -0.02f);
            _lidarRotorPivot = rotorGo.transform;
            Part(_lidarRotorPivot, "RotorBar", PrimitiveType.Cube,
                Vector3.zero, new Vector3(0f, 0f, 25f), new Vector3(0.135f, 0.016f, 0.026f), matGoldTrace);
            Part(_lidarRotorPivot, "RotorEmitter", PrimitiveType.Cube,
                new Vector3(0f, 0.006f, 0f), Vector3.zero, new Vector3(0.040f, 0.014f, 0.040f), matEyeCyan);

            // Hokuyo signature anodized orange-amber crown cap + status ring (y <= 0.368m, clear of FirstPerson cam)
            Part(rootT, "Lidar_TopCap", PrimitiveType.Cylinder,
                new Vector3(0f, 0.360f, -0.02f), Vector3.zero, new Vector3(0.176f, 0.010f, 0.176f), matHokuyoOrange);
            Part(rootT, "Lidar_TopStatusDot", PrimitiveType.Cylinder,
                new Vector3(0f, 0.371f, -0.02f), Vector3.zero, new Vector3(0.068f, 0.004f, 0.068f), _statusLedMaterial);

            // ==================== 5. SIGNATURE CYBER-MOUSE EARS & WHIP TAIL ====================
            BuildMouseEar(rootT, "CyberEar_L", new Vector3(-0.118f, 0.258f, 0.058f), new Vector3(-16f, -24f, 18f), matCarbon, matEyeCyan);
            BuildMouseEar(rootT, "CyberEar_R", new Vector3(0.118f, 0.258f, 0.058f), new Vector3(-16f, 24f, -18f), matCarbon, matEyeCyan);

            // Flexible spring antenna mouse tail sweeping up from rear chassis
            Part(rootT, "Tail_SpringBase", PrimitiveType.Cylinder,
                new Vector3(0f, 0.105f, -0.235f), new Vector3(-42f, 0f, 0f), new Vector3(0.022f, 0.028f, 0.022f), matGoldTrace);
            Part(rootT, "Tail_WhipWire", PrimitiveType.Cylinder,
                new Vector3(0f, 0.168f, -0.282f), new Vector3(-28f, 0f, 0f), new Vector3(0.010f, 0.058f, 0.010f), matSilver);
            Part(rootT, "Tail_BeaconTip", PrimitiveType.Sphere,
                new Vector3(0f, 0.224f, -0.312f), Vector3.zero, new Vector3(0.026f, 0.026f, 0.026f), _statusLedMaterial);
        }

        /// <summary>
        /// Animates differential wheel rotation, LiDAR mirror spin, and mission status LED color every frame.
        /// </summary>
        public void UpdateAnimation(float deltaTime, bool isMoving, RobotAction activeAction, float actionDuration, Color? statusColor = null)
        {
            // Spin internal LiDAR mirror continuously at 10 Hz
            if (_lidarRotorPivot != null)
            {
                _rotorYaw = (_rotorYaw + deltaTime * 1800f) % 360f;
                _lidarRotorPivot.localRotation = Quaternion.Euler(0f, _rotorYaw, 0f);
            }

            if (_statusLedMaterial != null && statusColor.HasValue)
            {
                var c = statusColor.Value;
                _statusLedMaterial.color = c;
                if (_statusLedMaterial.HasProperty("_EmissionColor"))
                    _statusLedMaterial.SetColor("_EmissionColor", c * 1.35f);
            }

            if (!isMoving || actionDuration <= 0.0001f)
                return;

            var stepFraction = deltaTime / actionDuration;
            if (activeAction == RobotAction.Forward)
            {
                // 1.0m forward -> radians = distance / WheelRadius
                var deg = (MazeLayout.CellSize / WheelRadius) * Mathf.Rad2Deg * stepFraction;
                _leftWheelPitch = (_leftWheelPitch + deg) % 360f;
                _rightWheelPitch = (_rightWheelPitch + deg) % 360f;
            }
            else if (activeAction == RobotAction.TurnLeft)
            {
                // Differential counter-rotation: left backward, right forward
                var arc = (Mathf.PI * 0.5f * 0.228f);
                var deg = (arc / WheelRadius) * Mathf.Rad2Deg * stepFraction;
                _leftWheelPitch = (_leftWheelPitch - deg) % 360f;
                _rightWheelPitch = (_rightWheelPitch + deg) % 360f;
            }
            else if (activeAction == RobotAction.TurnRight)
            {
                // Differential counter-rotation: left forward, right backward
                var arc = (Mathf.PI * 0.5f * 0.228f);
                var deg = (arc / WheelRadius) * Mathf.Rad2Deg * stepFraction;
                _leftWheelPitch = (_leftWheelPitch + deg) % 360f;
                _rightWheelPitch = (_rightWheelPitch - deg) % 360f;
            }

            if (_leftWheelPivot != null)
                _leftWheelPivot.localRotation = Quaternion.Euler(_leftWheelPitch, 0f, 0f);
            if (_rightWheelPivot != null)
                _rightWheelPivot.localRotation = Quaternion.Euler(_rightWheelPitch, 0f, 0f);
        }

        private static Transform BuildWheelAssembly(Transform parent, string name, float xPos,
            Material tireMat, Material rimMat, Material spokeMat, Material hubMat)
        {
            var pivotGo = new GameObject(name);
            pivotGo.transform.SetParent(parent, false);
            pivotGo.transform.localPosition = new Vector3(xPos, WheelRadius, -0.03f);
            var p = pivotGo.transform;

            // High-grip competition silicone tire
            Part(p, "Tire", PrimitiveType.Cylinder,
                Vector3.zero, new Vector3(0f, 0f, 90f), new Vector3(WheelRadius * 2f, 0.028f, WheelRadius * 2f), tireMat);

            // CNC anodized gold inner wheel rim
            Part(p, "Rim", PrimitiveType.Cylinder,
                Vector3.zero, new Vector3(0f, 0f, 90f), new Vector3(WheelRadius * 1.42f, 0.030f, WheelRadius * 1.42f), rimMat);

            // 3 crossed spokes so wheel spin is clearly visible
            var outward = xPos < 0f ? -0.031f : 0.031f;
            for (var s = 0; s < 3; s++)
            {
                Part(p, "Spoke_" + s, PrimitiveType.Cube,
                    new Vector3(outward, 0f, 0f), new Vector3(s * 60f, 0f, 0f),
                    new Vector3(0.005f, WheelRadius * 1.36f, 0.018f), spokeMat);
            }

            // Center silver axle locknut
            Part(p, "AxleNut", PrimitiveType.Cylinder,
                new Vector3(outward, 0f, 0f), new Vector3(0f, 0f, 90f), new Vector3(0.038f, 0.006f, 0.038f), hubMat);

            return p;
        }

        private static void BuildIrSensor(Transform parent, string name, Vector3 pos, float yawDeg,
            Material housingMat, Material lensMat)
        {
            var sensorGo = new GameObject(name);
            sensorGo.transform.SetParent(parent, false);
            sensorGo.transform.localPosition = pos;
            sensorGo.transform.localRotation = Quaternion.Euler(0f, yawDeg, 0f);

            Part(sensorGo.transform, "Housing", PrimitiveType.Cube,
                Vector3.zero, Vector3.zero, new Vector3(0.034f, 0.024f, 0.026f), housingMat);
            Part(sensorGo.transform, "EmitterLens", PrimitiveType.Sphere,
                new Vector3(0f, 0.002f, 0.013f), Vector3.zero, new Vector3(0.018f, 0.016f, 0.012f), lensMat);
        }

        private static void BuildMouseEar(Transform parent, string name, Vector3 pos, Vector3 euler,
            Material outerMat, Material innerGlowMat)
        {
            var earGo = new GameObject(name);
            earGo.transform.SetParent(parent, false);
            earGo.transform.localPosition = pos;
            earGo.transform.localRotation = Quaternion.Euler(euler);

            Part(earGo.transform, "EarShell", PrimitiveType.Cylinder,
                Vector3.zero, new Vector3(90f, 0f, 0f), new Vector3(0.095f, 0.008f, 0.095f), outerMat);
            Part(earGo.transform, "EarInnerRim", PrimitiveType.Cylinder,
                new Vector3(0f, 0f, 0.004f), new Vector3(90f, 0f, 0f), new Vector3(0.062f, 0.006f, 0.062f), innerGlowMat);
        }

        private static GameObject Part(Transform parent, string name, PrimitiveType type,
            Vector3 localPos, Vector3 localEuler, Vector3 localScale, Material material)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(localEuler);
            go.transform.localScale = localScale;

            // Immediately disable & destroy collider so LiDAR Physics.Raycast never hits the robot body
            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                col.enabled = false;
                if (Application.isPlaying)
                    UnityEngine.Object.Destroy(col);
                else
                    UnityEngine.Object.DestroyImmediate(col);
            }

            var renderer = go.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }
            return go;
        }

        private Material NewMaterial(string name, Color color, float smoothness, float metallic)
        {
            var shader = Shader.Find("Standard") ?? Shader.Find("Sprites/Default");
            var mat = new Material(shader) { name = name, color = color };
            if (mat.HasProperty("_Glossiness"))
                mat.SetFloat("_Glossiness", smoothness);
            if (mat.HasProperty("_Metallic"))
                mat.SetFloat("_Metallic", metallic);
            _materials.Add(mat);
            return mat;
        }

        private Material NewEmissiveMaterial(string name, Color color, float emissionIntensity)
        {
            var mat = NewMaterial(name, color, 0.85f, 0.1f);
            if (mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", color * emissionIntensity);
            }
            return mat;
        }

        public void Dispose()
        {
            if (_root != null)
            {
                if (Application.isPlaying)
                    UnityEngine.Object.Destroy(_root);
                else
                    UnityEngine.Object.DestroyImmediate(_root);
                _root = null;
            }
            for (var i = 0; i < _materials.Count; i++)
            {
                if (_materials[i] != null)
                {
                    if (Application.isPlaying)
                        UnityEngine.Object.Destroy(_materials[i]);
                    else
                        UnityEngine.Object.DestroyImmediate(_materials[i]);
                }
            }
            _materials.Clear();
            _leftWheelPivot = null;
            _rightWheelPivot = null;
            _lidarRotorPivot = null;
            _statusLedMaterial = null;
        }
    }
}
