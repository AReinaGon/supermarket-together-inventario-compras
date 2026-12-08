using System;
using System.Collections.Generic;
using Mirror;
using UnityEngine;
using UnityEngine.Rendering;

namespace InventarioCompras
{
    // Independent cosmetic objects: never equip a native item or touch cargo,
    // character bones, colliders, saved props or Unity's shared random stream.
    internal sealed class SmokeBreakVisual : IDisposable
    {
        private readonly PlayerNetwork actor;
        private readonly List<Material> materials = new List<Material>();
        private readonly System.Random random;
        private GameObject root, joint, lighter, flame, ember;
        private GameObject rightHand,leftHand;
        private SmokeBreakArmPose arms;
        private Material emberMaterial;
        private Texture2D texture;
        private ParticleSystem smoke;
        private double nextWisp, nextBreath;
        private bool disposed;
        public double StartedAt { get; }
        public SmokeBreakVisual(PlayerNetwork player, double start)
        {
            actor = player; StartedAt = start; random = new System.Random(unchecked((int)player.netId * 7919));
            try { Build(); }
            catch { Dispose(); throw; }
        }
        private Material Solid(Color color)
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default");
            if (!shader) throw new InvalidOperationException("No se encontró un material para los objetos de la pausa.");
            var material = new Material(shader) { hideFlags = HideFlags.DontSave };
            material.color = color; materials.Add(material); return material;
        }
        private static GameObject Node(string name, Transform parent)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.DontSave }; go.transform.SetParent(parent, false); return go;
        }
        private static GameObject Part(string name, PrimitiveType shape, Transform parent, Vector3 position, Vector3 scale, Material material)
        {
            var go = GameObject.CreatePrimitive(shape); go.name = name; go.hideFlags = HideFlags.DontSave;
            go.transform.SetParent(parent, false); go.transform.localPosition = position; go.transform.localScale = scale;
            var collider = go.GetComponent<Collider>(); if (collider) { collider.enabled = false; UnityEngine.Object.Destroy(collider); }
            var renderer = go.GetComponent<Renderer>(); renderer.sharedMaterial = material; renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            return go;
        }
        private GameObject Hand(Transform parent, Material skin)
        {
            var hand=Node("Mano de apoyo",parent);
            Part("Mano sencilla", PrimitiveType.Sphere, hand.transform, new Vector3(.012f,-.044f,.008f), new Vector3(.055f,.065f,.045f), skin);
            for (int i = 0; i < 3; i++)
                Part("Dedo", PrimitiveType.Capsule, hand.transform, new Vector3(-.012f+i*.012f,-.019f,.012f), new Vector3(.011f,.021f,.011f), skin).transform.localRotation = Quaternion.Euler(55,0,0);
            return hand;
        }
        private void Build()
        {
            root = Node("InventarioCompras_PausaVisual", null);
            joint = Node("Porro", root.transform); lighter = Node("Mechero", root.transform);
            var paper = Solid(new Color(.83f,.80f,.66f)); var filter = Solid(new Color(.59f,.39f,.20f));
            var metal = Solid(new Color(.65f,.68f,.70f)); var body = Solid(new Color(.15f,.35f,.83f));
            emberMaterial = Solid(new Color(.15f,.13f,.12f));
            var cylinder = Part("Papel", PrimitiveType.Cylinder, joint.transform, new Vector3(0,0,.063f), new Vector3(.009f,.048f,.009f), paper);
            cylinder.transform.localRotation = Quaternion.Euler(90,0,0);
            Part("Filtro", PrimitiveType.Cylinder, joint.transform, new Vector3(0,0,.008f), new Vector3(.0094f,.014f,.0094f), filter).transform.localRotation = Quaternion.Euler(90,0,0);
            ember = Part("Punta", PrimitiveType.Sphere, joint.transform, new Vector3(0,0,.113f), new Vector3(.010f,.010f,.013f), emberMaterial);
            Part("Cuerpo", PrimitiveType.Cube, lighter.transform, Vector3.zero, new Vector3(.028f,.055f,.018f), body);
            Part("Metal", PrimitiveType.Cube, lighter.transform, new Vector3(0,.032f,0), new Vector3(.029f,.014f,.02f), metal);
            flame = Part("Llama", PrimitiveType.Sphere, lighter.transform, new Vector3(0,.061f,0), new Vector3(.014f,.039f,.014f), Solid(new Color(1,.46f,.035f)));
            Part("Centro de llama", PrimitiveType.Sphere, flame.transform, new Vector3(0,-.12f,0), new Vector3(.48f,.65f,.48f), Solid(new Color(1,.93f,.52f)));
            var skin = Solid(new Color(.63f,.41f,.28f)); rightHand=Hand(joint.transform,skin); leftHand=Hand(lighter.transform,skin);
            if(!actor.isLocalPlayer) arms=new SmokeBreakArmPose(actor);
            BuildSmoke();
        }
        private void BuildSmoke()
        {
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent");
            if (!shader) throw new InvalidOperationException("No se encontró un material para el humo.");
            var material = new Material(shader) { hideFlags = HideFlags.DontSave, renderQueue = 3000 }; materials.Add(material);
            texture = new Texture2D(32,32,TextureFormat.RGBA32,false) { hideFlags = HideFlags.DontSave, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color[1024];
            for (int y=0;y<32;y++) for (int x=0;x<32;x++)
            {
                float radius = Mathf.Sqrt(Mathf.Pow((x-15.5f)/15.5f,2)+Mathf.Pow((y-15.5f)/15.5f,2));
                pixels[y*32+x] = new Color(1,1,1,Mathf.Pow(Mathf.Max(0,1-radius),2));
            }
            texture.SetPixels(pixels); texture.Apply();
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap",texture);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex",texture);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor",Color.white);
            if (material.HasProperty("_Color")) material.SetColor("_Color",Color.white);
            if (material.HasProperty("_Surface")) material.SetFloat("_Surface",1);
            if (material.HasProperty("_SrcBlend")) material.SetInt("_SrcBlend",(int)BlendMode.SrcAlpha);
            if (material.HasProperty("_DstBlend")) material.SetInt("_DstBlend",(int)BlendMode.OneMinusSrcAlpha);
            if (material.HasProperty("_ZWrite")) material.SetInt("_ZWrite",0);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            smoke = Node("Humo",root.transform).AddComponent<ParticleSystem>();
            smoke.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            smoke.useAutoRandomSeed = false; smoke.randomSeed = actor.netId + 197u;
            var main = smoke.main; main.loop = true; main.playOnAwake = false; main.useUnscaledTime = true;
            main.maxParticles = 80; main.startLifetime = 2.2f; main.startSpeed = 0; main.startSize = .12f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = smoke.emission; emission.enabled = false;
            var shape = smoke.shape; shape.enabled = false;
            var size = smoke.sizeOverLifetime; size.enabled = true; size.size = new ParticleSystem.MinMaxCurve(1,AnimationCurve.Linear(0,.3f,1,3.8f));
            var color = smoke.colorOverLifetime; color.enabled = true;
            var gradient = new Gradient(); gradient.SetKeys(new[] { new GradientColorKey(Color.white,0),new GradientColorKey(Color.white,1) },
                new[] { new GradientAlphaKey(0,0),new GradientAlphaKey(1,.15f),new GradientAlphaKey(0,1) });
            color.color = gradient;
            var renderer = smoke.GetComponent<ParticleSystemRenderer>(); renderer.sharedMaterial = material; renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            smoke.Play();
        }
        private float Random(float low,float high) => low+(high-low)*(float)random.NextDouble();
        private void Emit(Vector3 position,Vector3 velocity,bool breath)
        {
            smoke.Emit(new ParticleSystem.EmitParams { position=position,velocity=velocity,
                startSize=breath?Random(.11f,.19f):Random(.035f,.055f),startLifetime=breath?2.3f:1.6f,
                startColor=new Color(.79f,.82f,.83f,breath?.3f:.20f) },1);
        }
        public bool Tick()
        {
            if (disposed || !actor || actor.equippedItem != 0 || !GameData.Instance) return false;
            double elapsed = NetworkTime.time-StartedAt;
            var pose = SmokeBreakRules.Pose(elapsed); if (pose.Complete) return false;
            Transform frame = actor.transform;
            var sync = actor.GetComponent<PlayerSyncCharacter>();
            bool local = actor.isLocalPlayer && Camera.main;
            Vector3 position = sync && sync.headOBJ ? sync.headOBJ.transform.position : actor.transform.position + Vector3.up*1.5f;
            if (local) { frame=Camera.main.transform; position=frame.position; }
            Quaternion rotation=local?frame.rotation:frame.rotation*Quaternion.Euler(sync?-sync.headAngle:0,0,0);
            root.transform.SetPositionAndRotation(position,rotation); frame=root.transform;
            float clip = local ? Mathf.Max(.48f,Camera.main.nearClipPlane+.22f) : .22f;
            float mouthClip=local?Mathf.Max(clip*.72f,Camera.main.nearClipPlane+.12f):clip*.72f;
            joint.transform.localPosition=Vector3.Lerp(new Vector3(.20f,local?-.18f:-.36f,clip),new Vector3(.035f,local?-.08f:-.035f,mouthClip),pose.Mouth);
            joint.transform.localRotation=Quaternion.Euler(-14,-38,0);
            Vector3 tip=joint.transform.TransformPoint(new Vector3(0,0,.113f));
            float lightMove=Mathf.SmoothStep(0,1,(float)(elapsed-.2)/.5f)*(1-Mathf.SmoothStep(0,1,(float)(elapsed-2.3)/.45f));
            lighter.transform.position=Vector3.Lerp(root.transform.TransformPoint(new Vector3(-.13f,-.45f,clip)),tip-frame.up*.062f,lightMove);
            lighter.SetActive(elapsed<2.8);
            if(arms!=null)
            {
                rightHand.SetActive(!arms.Pose(true,joint.transform.TransformPoint(new Vector3(.012f,-.025f,.012f))));
                if(elapsed<2.8) leftHand.SetActive(!arms.Pose(false,lighter.transform.TransformPoint(new Vector3(0,-.015f,0))));
            }
            flame.SetActive(pose.Flame);
            flame.transform.localScale=new Vector3(.014f,.035f+.008f*Mathf.Sin((float)elapsed*39),.014f);
            emberMaterial.color=pose.Lit?new Color(1,.17f+pose.Mouth*.26f,.025f):new Color(.15f,.13f,.12f);
            if (pose.Lit && elapsed>=nextWisp)
            { nextWisp=elapsed+.12; Emit(tip,frame.up*.16f+frame.right*Random(-.035f,.035f),false); }
            if (pose.Exhale>0 && elapsed>=nextBreath)
            {
                nextBreath=elapsed+.045;
                Vector3 mouth=root.transform.TransformPoint(new Vector3(0,local?-.025f:0,local?clip*.8f:.13f));
                Emit(mouth,frame.forward*Random(.35f,.65f)+frame.up*.18f+frame.right*Random(-.07f,.07f),true);
            }
            return true;
        }
        public void RestorePose() => arms?.Restore();
        public void Dispose()
        {
            if (disposed) return; disposed=true;
            RestorePose();
            if (root) { root.SetActive(false); UnityEngine.Object.Destroy(root); }
            foreach (var material in materials) if (material) UnityEngine.Object.Destroy(material);
            materials.Clear(); if (texture) UnityEngine.Object.Destroy(texture);
        }
    }
}
