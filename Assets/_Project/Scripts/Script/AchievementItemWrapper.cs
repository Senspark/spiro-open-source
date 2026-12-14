using System;
using System.Collections.Generic;
using Spiro.Shared;
using UnityEngine;

public class AchievementItemWrapper : MonoBehaviour
{
    [SerializeField] private AchievementItemCell[] items;

    private void OnEnable()
    {
        foreach (var item in items)
            item.gameObject.SetActive(false);
    }

    public void SetData(List<(PersonalBestData data, PersonalBestDataEntry dataEntry, Action<PersonalBestData, PersonalBestDataEntry> openInfo)> list, bool isReadOnly = false)
    {
        for (int i = 0; i < items.Length; i++)
        {
            if (items[i] == null) continue;

            if (i < list.Count)
            {
                var (data, dataEntry, openInfo) = list[i];
                items[i].gameObject.SetActive(true);
                items[i].SetData(data, dataEntry, openInfo, isReadOnly);
            }
            else
            {
                items[i].gameObject.SetActive(false);
            }
        }
    }

    public void SetData(List<(RewardData data, RewardDataEntry dataEntry, Action<RewardData, RewardDataEntry> openInfo)> list, bool isReadOnly = false)
    {
        for (int i = 0; i < items.Length; i++)
        {
            if (items[i] == null) continue;

            if (i < list.Count)
            {
                var (data, dataEntry, openInfo) = list[i];
                items[i].gameObject.SetActive(true);
                items[i].SetData(data, dataEntry, openInfo, isReadOnly);
            }
            else
            {
                items[i].gameObject.SetActive(false);
            }
        }
    }

    public int GetDataCount()
    {
        return items.Length;
    }
}
