using UnityEngine;

public class GameOver : MonoBehaviour
{

    //[SerializeField] private GameObject HydraulicWall;
    void Start()
    {
        
    }

    void Update()
    {
        
    }

    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Hydraulic Wall"))
        {
            Debug.Log("Game Over");
        }
    }
}
