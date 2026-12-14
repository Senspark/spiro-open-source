using System.Linq;
using UnityEngine;

public class PedestalGroup : MonoBehaviour
{
    [SerializeField] private PedestalController[] pedestals;

    private void Awake()
    {
        for (int i = 0; i < pedestals.Length; i++)
        {
            var pedestal = pedestals[i];
            if (pedestal)
                pedestal.SetIndex(i);
        }
        
        this.transform.position = Vector3.zero;
    }

    public void RemoveOldLandscapes()
    {
        foreach (var pedestal in pedestals)
        {
            if (pedestal)
                pedestal.RemoveOldLandscape();
        }
    }

    public void EnableGroup(bool enable)
    {
        gameObject.SetActive(enable);
    }

    public void EnableHandAnimation(bool enable)
    {
        foreach (var pedestal in pedestals)
        {
            if (pedestal)
                pedestal.EnableHandAnimation(enable);
        }
    }

    public void EnableUnequipButton(bool enable)
    {
        foreach (var pedestal in pedestals)
        {
            if (pedestal)
                pedestal.EnableUnequipButton(enable);
        }
    }

    public Transform GetDecorPosition(int index)
    {
        int validIndex = 0;
        foreach (var pedestal in pedestals)
        {
            if (!pedestal) continue;
            if (validIndex == index)
                return pedestal.GetDecorPosition();
            validIndex++;
        }
        return transform;
    }

    public int GetPedestalCount()
    {
        int count = 0;
        foreach (var pedestal in pedestals)
        {
            if (pedestal) count++;
        }
        return count;
    }
    
    public void RemoveDecorPosition(int index)
    {
        var pedestalControllers = pedestals.Where(p => p != null).ToList();

        if (pedestalControllers.Count > index)
        {
            Transform decorPosNode = pedestalControllers[index].GetDecorPosition();
            foreach (Transform child in decorPosNode)
            {
                Destroy(child.gameObject);
            }
        }
    }

    public void UpdateSortingOrder(int index)
    {
        var pedestal = pedestals[index];
        pedestal.UpdateSortingOrder();
    }
}
