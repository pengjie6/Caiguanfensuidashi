using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 激励广告确认弹窗。
///
/// 用法一（旧接口，兼容保留）：AdConfirm.Show(Action)
///   看完广告成功后回调一次，失败/关闭不回调。
///
/// 用法二（推荐）：AdConfirm.Show(Action&lt;bool&gt;)
///   true  = 完整看完广告，调用方发放对应奖励；
///   false = 播放失败或用户直接关闭面板（此时调用方不发货）。
///   失败后用户可以在面板里重新点确认重试，重试成功仍会回调 true。
///
/// 实际拉起广告统一走 CustomAdvertisingManager（内部为抖音 TTSDK 激励视频），
/// 复用其"同一时刻只允许一个全屏广告"的全局锁。
/// </summary>
public class AdConfirm : MonoBehaviour
{
    private static AdConfirm instance;

    [SerializeField] private Button btnClose;
    [SerializeField] private Button btnConfirm;

    /// <summary>结果回调：true = 看完广告可发货；false = 失败或中途关闭。</summary>
    private Action<bool> resultCallback;

    /// <summary>本次弹窗是否已成功看完广告（防止成功后关闭面板再补发 false）。</summary>
    private bool rewarded;

    /// <summary>旧接口：只关心"看完广告"这一个事件。</summary>
    public static void Show(Action callBack)
    {
        ShowInternal(success => callBack?.Invoke());
    }

    /// <summary>新接口：把成功/失败结果回传给调用方。</summary>
    public static void Show(Action<bool> callBack)
    {
        ShowInternal(callBack);
    }

    private static void ShowInternal(Action<bool> callBack)
    {
        if (instance == null)
        {
            // 加载 AdConfirm 预制体
            GameObject prefab = Resources.Load<GameObject>("AdConfirm");
            if (prefab == null)
            {
                Debug.LogError("AdConfirm 预制体未找到，请确保其位于 Resources 文件夹中。");
                callBack?.Invoke(false);
                return;
            }

            // 实例化 AdConfirm
            GameObject adConfirmInstance = Instantiate(prefab);
            instance = adConfirmInstance.GetComponent<AdConfirm>();

            if (instance == null)
            {
                Debug.LogError("AdConfirm 脚本未附加到预制体上，请检查预制体设置。");
                Destroy(adConfirmInstance);
                callBack?.Invoke(false);
                return;
            }
        }

        // 设置回调并显示弹窗
        instance.resultCallback = callBack;
        instance.rewarded = false;
        instance.gameObject.SetActive(true);
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
        btnClose?.onClick.AddListener(this.OnClose);
        btnConfirm?.onClick.AddListener(this.OnConfirm);
    }

    private void OnDisable()
    {
        // 面板被外部关掉（而非看完广告正常关闭）时，也要通知调用方"没拿到奖励"，
        // 避免上层界面一直等待结果。rewarded == true 时说明已经正常发货，这里跳过。
        if (!rewarded)
        {
            SendResult(false);
        }
    }


    private void OnClose()
    {
        this.gameObject.SetActive(false);
    }

    void OnConfirm()
    {
#if UNITY_EDITOR
        // 编辑器里没有真机激励视频，点确认即视为看完，直接发货，方便测试
        rewarded = true;
        SendResult(true);
        OnClose();
#else
        if (CustomAdvertisingManager.Instance == null)
        {
            Debug.LogError("[广告] 广告管理器未初始化，无法播放广告");
            SendResult(false);
            OnAdError("广告服务未初始化");
            return;
        }

        // 统一走全局广告出口（带"同一时刻只有一个全屏广告"的保护）
        CustomAdvertisingManager.Instance.ShowVideo(
            success =>
            {
                if (success)
                {
                    OnAdWatched();
                }
                else
                {
                    SendResult(false);
                    OnAdError("广告加载或播放失败");
                }
            },
            "AdConfirm");
#endif
    }

    private void OnAdWatched()
    {
        Debug.Log("广告观看完成");
        rewarded = true;
        SendResult(true);
        OnClose();
    }

    private void SendResult(bool success)
    {
        if (success)
        {
            // 成功结果只发一次，防止重复发货
            if (rewarded)
            {
                resultCallback?.Invoke(true);
                resultCallback = null;
            }
        }
        else
        {
            // 失败结果可以多次发送（调用方对 false 一般都是无操作，不发货），
            // 用户重试成功后仍能收到 true
            resultCallback?.Invoke(false);
        }
    }

    private void OnAdError(string errorMessage)
    {
        Debug.LogError($"广告播放失败: {errorMessage}");
        // 加载 AdError 预制体
        GameObject adErrorPrefab = Resources.Load<GameObject>("AdError");
        if (adErrorPrefab != null)
        {
            // 实例化 AdError
            GameObject adErrorInstance = Instantiate(adErrorPrefab, transform.position, Quaternion.identity);
            // 1 秒后销毁实例
            Destroy(adErrorInstance, 1.5f);
        }
        else
        {
            Debug.LogError("AdError 预制体未找到，请确保其位于 Resources 文件夹中。");
        }
    }
}
