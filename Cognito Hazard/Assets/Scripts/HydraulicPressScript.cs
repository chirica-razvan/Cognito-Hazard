using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.EventSystems;

public class HydraulicPressScript : MonoBehaviour
{

    [SerializeField] private GameObject HydraulicPress;
    private bool isMoving = false;
    public AudioClip hydraulicSound;

    [SerializeField] private Transform playerTarget;
    [SerializeField] private float distance = 35.5f;
    [SerializeField] private float durationInSeconds = 180f;
    private float speed;
    private float distanceTraveled = 0f;
    private float moveDirection = 1f;

    void Start()
    {

        speed = distance / durationInSeconds;
    }

    void StartMoving()
    {
        if (distanceTraveled >= distance)
            return;

        isMoving = true;
        Debug.Log("Hydraulic Press is moving forward.");
        if (hydraulicSound != null)
        {
            AudioSource.PlayClipAtPoint(hydraulicSound, transform.position, 1f);
        }

        if (playerTarget != null)
        {
            Vector3 pressPos = HydraulicPress.transform.position;
            Vector3 playerPos = playerTarget.position;

            float deltaZ = playerPos.z - pressPos.z;
            distance = Mathf.Abs(deltaZ);
            moveDirection = Mathf.Sign(deltaZ);
        }
    }

    void StopMoving()
    {
        isMoving = false;
        Debug.Log("Hydraulic Press has stopped moving.");
    }

    // Update is called once per frame
    void Update()
    {
        if (Input.GetKeyDown(KeyCode.Space))
            StartMoving();

        if (Input.GetKeyDown(KeyCode.Backspace))
            StopMoving();


        if (isMoving)
        {
            float step = speed * Time.deltaTime;
            float remaining = distance - distanceTraveled;

            if (step >= remaining)
                step = remaining;

            HydraulicPress.transform.Translate(0f, 0f, moveDirection * step, Space.World);

            distanceTraveled += step;

            if (distanceTraveled >= distance)
                StopMoving();
        }
    }
}
