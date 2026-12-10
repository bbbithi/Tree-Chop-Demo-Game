using TMPro;
using UnityEngine;

[RequireComponent(typeof(TMP_Text))]
public sealed class WoodCountSign : MonoBehaviour
{
    [SerializeField, Min(1)] private int goal = 15;
    [SerializeField] private string heading = "FIREWOOD";

    private TMP_Text label;
    private WoodPieceBasketCollector collector;

    private void Awake()
    {
        label = GetComponent<TMP_Text>();
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Overflow;
    }

    private void Start()
    {
        collector = FindFirstObjectByType<WoodPieceBasketCollector>();
        if (collector != null)
        {
            collector.PieceCollected += Refresh;
            Refresh(collector.CollectedCount);
        }
        else
        {
            Refresh(0);
        }
    }

    private void OnDestroy()
    {
        if (collector != null)
            collector.PieceCollected -= Refresh;
    }

    private void Refresh(int count)
    {
        if (label != null)
            label.text = heading + "\n" + count + " / " + goal;
    }
}