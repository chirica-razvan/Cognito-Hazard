using UnityEngine;

public class HydraulicPressScript : MonoBehaviour
{

    [SerializeField] private GameObject HydraulicPress;
    private bool isMoving = false;
    public float speed = 2f;
    public AudioClip hydraulicSound;

    void Start()
    {
        
    }

    // Update is called once per frame
    void Update()
    {
        if (Input.GetKeyDown(KeyCode.W))
        {
            isMoving = true;
            Debug.Log("Hydraulic Press is moving forward.");
            if (hydraulicSound != null)
            {
                AudioSource.PlayClipAtPoint(hydraulicSound, transform.position, 1f);
            }
        }

        if (Input.GetKeyDown(KeyCode.S))
        {
            isMoving = false;
            Debug.Log("Hydraulic Press has stopped moving.");
        }

        if (isMoving)
        {
            HydraulicPress.transform.Translate(Vector3.forward * speed * Time.deltaTime);
        }
    }
}
