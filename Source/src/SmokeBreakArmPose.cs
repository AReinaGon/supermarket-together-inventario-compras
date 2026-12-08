using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations.Rigging;

namespace InventarioCompras
{
    internal sealed class SmokeBreakArmPose
    {
        private readonly PlayerNetwork actor;
        private readonly Dictionary<Transform,Quaternion> original = new Dictionary<Transform,Quaternion>();
        private TwoBoneIKConstraint right,left;
        private GameObject boundCharacter;
        public SmokeBreakArmPose(PlayerNetwork player) { actor=player; }
        // Restore before animation evaluation, and on every cancellation. The
        // character's native rig, equipment and IK target data remain untouched.
        public void Restore()
        {
            foreach(var pair in original) if(pair.Key) pair.Key.localRotation=pair.Value;
            original.Clear();
        }
        private void Bind()
        {
            if(!actor) return;
            var sync=actor.GetComponent<PlayerSyncCharacter>();
            var character=sync?sync.characterOBJ:null;
            if(character!=boundCharacter) { Restore(); right=left=null; boundCharacter=character; }
            if(right && left) return;
            if(!character) return;
            var r=character.transform.Find("Rig/RigHandIK");
            var l=character.transform.Find("Rig/LeftHandIK");
            right=r?r.GetComponent<TwoBoneIKConstraint>():null;
            left=l?l.GetComponent<TwoBoneIKConstraint>():null;
        }
        public bool Pose(bool rightHand,Vector3 target)
        {
            Bind(); var constraint=rightHand?right:left;
            if(!constraint) return false;
            var data=constraint.data;
            var upper=data.root; var lower=data.mid; var hand=data.tip;
            if(!upper || !lower || !hand) return false;
            Vector3 a=upper.position,b=lower.position,c=hand.position;
            Vector3 direction=target-a; float requested=direction.magnitude;
            if(requested<.0001f || !SmokeBreakPoseMath.Elbow((b-a).magnitude,(c-b).magnitude,requested,out double distance,out double along,out double height)) return false;
            foreach(var bone in new[]{upper,lower,hand}) if(!original.ContainsKey(bone)) original[bone]=bone.localRotation;
            direction/=requested;
            Vector3 hint=actor.transform.right*(rightHand?1:-1)*.4f-actor.transform.up*.7f+actor.transform.forward*.12f;
            Vector3 bend=Vector3.ProjectOnPlane(hint,direction).normalized;
            if(bend.sqrMagnitude<.001f) bend=Vector3.Cross(direction,actor.transform.forward).normalized;
            Vector3 elbow=a+direction*(float)along+bend*(float)height;
            Vector3 reach=a+direction*(float)distance;
            upper.rotation=Quaternion.FromToRotation(b-a,elbow-a)*upper.rotation;
            lower.rotation=Quaternion.FromToRotation(hand.position-lower.position,reach-lower.position)*lower.rotation;
            return true;
        }
    }
}
