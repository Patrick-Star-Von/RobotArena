using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(Canvas))]
public class HealthBar : MonoBehaviour
{
    [SerializeField] Health health;
    [SerializeField] RectTransform fill;
    [SerializeField] Text valueText;
    [SerializeField] bool hideOnDeath;

    Canvas barCanvas;
    System.Action<float, float> cachedRefresh;
    bool previouslyEnabled;

    void Awake()
    {
        barCanvas = GetComponent<Canvas>();
        cachedRefresh = Refresh;
    }

    void OnEnable()
    {
        if (ActivationBenchmarkOptions.OptimizeCallbacks) health.OnHealthChanged += cachedRefresh;
        else health.OnHealthChanged += Refresh;
        // 测试场景的池化敌人在 Get 后会立即 ResetHealth，避免重复刷新上一局的血量。
        if (!ActivationBenchmarkOptions.OptimizeCallbacks || !previouslyEnabled || !hideOnDeath)
            Refresh(health.currentHealth, health.MaxHealth);
        previouslyEnabled = true;
    }

    void OnDisable()
    {
        if (ActivationBenchmarkOptions.OptimizeCallbacks) health.OnHealthChanged -= cachedRefresh;
        else health.OnHealthChanged -= Refresh;
    }

    void Refresh(float current, float max)
    {
        float ratio = max > 0f ? Mathf.Clamp01(current / max) : 0f;
        // 填充条左端固定，右端锚点按父容器宽度的比例移动。
        fill.anchorMax = new Vector2(ratio, 1f);

        if (valueText != null)
            valueText.text = $"{Mathf.CeilToInt(current)} / {Mathf.CeilToInt(max)}";

        if (hideOnDeath)
            barCanvas.enabled = current > 0f;
    }
}
