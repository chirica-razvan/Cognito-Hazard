using UnityEngine;
using UnityEngine.Rendering;

public class Destroyable : MonoBehaviour
{
    public ParticleSystem shatterPrefab;
    public AudioClip shatterSound;

    public void TriggerShatter()
    {
        if (shatterSound != null)
        {
            AudioSource.PlayClipAtPoint(shatterSound, transform.position, 1f);
        }

        if (shatterPrefab == null) return;

        ParticleSystem instance = Instantiate(shatterPrefab, transform.position, Quaternion.identity);
        ParticleSystemRenderer psRenderer = instance.GetComponent<ParticleSystemRenderer>();

        MeshRenderer meshRend = GetComponentInChildren<MeshRenderer>();

        if (meshRend != null)
        {
            Material tvMat = meshRend.sharedMaterial;
            Texture targetTex = null;

            if (tvMat.mainTexture != null)
            {
                targetTex = tvMat.mainTexture;
            }
            else if (tvMat.HasProperty("_BaseMap"))
            {
                targetTex = tvMat.GetTexture("_BaseMap");
            }

            if (targetTex != null)
            {
                psRenderer.material.mainTexture = targetTex;
                if (psRenderer.material.HasProperty("_BaseMap"))
                {
                    psRenderer.material.SetTexture("_BaseMap", targetTex);
                }
            }
            else
            {
                Debug.LogWarning("Materialul TV-ului nu are nicio textura atasata! (Doar culoare)");
            }
        }

        instance.Play();
        Destroy(gameObject);
    }

    private void OnTriggerEnter(Collider collider)
    {
        if (collider.gameObject.CompareTag("Hydraulic Wall"))
        {
            Debug.Log("Object destroyed by Hydraulic Wall trigger.");
            TriggerShatter();
        }
    }
    void Start()
    {
        
    }

    // Update is called once per frame
    void Update()
    {
        
    }
}
