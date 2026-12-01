using UnityEngine;

/// <summary>
/// Plays a one-shot FBX animation (Animator or legacy Animation) on spawn and automatically
/// cleans up the GameObject after the animation finishes.
/// </summary>
public class OneShotFbxAnimation : MonoBehaviour
{
    public float lifetime = 2.5f;

    private void Start()
    {
        Animator anim = GetComponentInChildren<Animator>();
        if (anim != null)
        {
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            if (anim.runtimeAnimatorController != null && anim.runtimeAnimatorController.animationClips.Length > 0)
            {
                float clipLen = anim.runtimeAnimatorController.animationClips[0].length;
                if (clipLen > 0.1f)
                {
                    lifetime = Mathf.Max(lifetime, clipLen + 0.25f);
                }
            }
        }

        Animation legacyAnim = GetComponentInChildren<Animation>();
        if (legacyAnim != null && legacyAnim.clip != null)
        {
            legacyAnim.Play();
            lifetime = Mathf.Max(lifetime, legacyAnim.clip.length + 0.25f);
        }

        Destroy(gameObject, lifetime);
    }
}
