// ============================================================================
// WebGLQuietGuard.jslib  (v11)
// 新建文件，不改动任何现有插件。只在 WebGL 构建时被 Emscripten 打包，
// Android / iOS / Editor 构建完全不受影响。
//
// ============================ 它解决什么 ============================
// 日志里那一大片红字，来源只有两类，且都不是游戏 bug：
//
// ① Trying to get length of sound which is not loaded.
//    FMOD 在音频还没解码完时被问"这个 clip 多长"，只能回一句"没加载"。
//    抖音把中长音频交给 StarkAudio 流式播放，数据不进包，
//    所以 loadState 永远是 Unloaded —— 这条 warning 是平台特性带来的必然产物，
//    每播一次就刷一条，纯噪音。
//
// ② request ... errNo 21100（url not in domain list）
//    Unity 自家遥测在引擎启动瞬间各发一次请求：
//      config.uca.cloud.unity3d.com   （Unity Cloud Analytics 配置）
//      cdp.cloud.unity.cn/config      （中国版 Cloud Diagnostics）
//      cdp.cloud.unity3d.com/v1/events（事件上报，会反复发）
//    再加上原厂业务接口 api.playgendary.com/v1/info/time。
//    抖音容器把它们全拦在白名单外 → 每条都会在控制台刷一大段堆栈。
//    这些请求注定失败、失败也不影响任何玩法，纯噪音。
//
// ============================ 为什么必须写在 JS 层 ============================
// 这两批日志都不经过 C#：
//   ① 是 FMOD（C++）经引擎的 out()/err() 打的；
//   ② 是引擎 preRun 阶段发的请求，那时 C# 还没开始跑。
// 所以只能在这一层接管。
//
// ==================== 关键细节：Unity 的日志是"提前绑定"的 ====================
// 已构建产物 tt-minigame/webgl.framework.js 里有两行：
//     var out = Module["print"] || console.log.bind(console);
//     var err = Module["printErr"] || console.warn.bind(console);
// 注意是 console.log.bind(console) —— 绑定发生在模块初始化那一刻，
// 之后再替换 console.log 也影响不到 out/err。
// 所以本补丁做两件事，缺一不可：
//   (a) 重新赋值 out / err 这两个变量本身  → 拦住引擎与 FMOD 的日志（治 ①）
//   (b) 包装 console.*                   → 拦住 tmg-core.js 直接调用的
//                                          console.error（那些 21100 堆栈，治 ②）
//
// ============================ 只静音下面这些 ============================
// 匹配规则极窄，其余日志（[广告] / DEBUG/CallBridge / 任何真实报错）
// 一律原样放行。另外 6 秒后补一条汇总，说明静音了多少条 —— 信息不会真丢。
// ============================================================================

mergeInto(LibraryManager.library, {

  // __postset 在 framework 初始化时立刻执行一次（Emscripten 保证），
  // 早于 preRun —— 那时 out/err 已经赋值完毕，正是接管的时机。
  $WBQuietGuard__postset: 'try { if (typeof WBQuietGuard === "function") WBQuietGuard(); } catch (e) {}',

  $WBQuietGuard: function () {
    var g = (typeof globalThis !== "undefined") ? globalThis
          : (typeof window !== "undefined") ? window
          : (typeof self !== "undefined") ? self : null;

    if (!g || !g.console) {
      return;
    }

    // 幂等：postset 跑一次后，C# 兜底再调一次也不会重复包装
    if (g.__wbQuietGuardState) {
      return;
    }

    var state = { console: false, out: false, reruns: 0 };
    g.__wbQuietGuardState = state;

    // ---- 需要静音的特征串（命中任意一条即丢弃）----
    var NOISE = [
      // ① 音频未解码的 length 询问（抖音流式播放的必然产物）
      "Trying to get length of sound which is not loaded",

      // ② 抖音域名白名单拒绝（几种常见写法都覆盖）
      "not in domain list",
      'errNo":21100',
      "errNo:21100",
      "\u4e0d\u5728\u914d\u7f6e\u7684\u57df\u540d\u767d\u540d\u5355\u4e2d",

      // ③ 上面那几台 Unity 遥测 / 原厂接口的请求失败外壳日志
      "request error, url: https://api.playgendary.com",
      "request error, url: https://config.uca.cloud.unity3d.com",
      "request error, url: https://cdp.cloud.unity3d.com",
      "request error, url: https://cdp.cloud.unity.cn",
      "request https://api.playgendary.com",
      "request https://config.uca.cloud.unity3d.com",
      "request https://cdp.cloud.unity3d.com",
      "request https://cdp.cloud.unity.cn"
    ];

    var suppressed = 0;
    var summaryTimer = null;

    var isNoise = function (text) {
      for (var i = 0; i < NOISE.length; i++) {
        if (text.indexOf(NOISE[i]) !== -1) {
          return true;
        }
      }
      return false;
    };

    // 只检查第一个参数；非字符串（对象 / Error）先尝试取 message
    var pickText = function (args) {
      if (!args || args.length === 0) {
        return "";
      }
      var first = args[0];
      if (typeof first === "string") {
        return first;
      }
      if (first && typeof first.message === "string") {
        return first.message;
      }
      return "";
    };

    // 6 秒后打一条汇总，保证"静音"这件事本身可被看见
    var bump = function () {
      suppressed++;
      if (summaryTimer !== null) {
        return;
      }
      summaryTimer = g.setTimeout(function () {
        summaryTimer = null;
        try {
          // 这条不含任何噪音关键词，会正常通过过滤器
          g.console.log("[WebGL补丁v11] 已静音 " + suppressed +
            " 条已知无关日志（音效长度警告 / Unity 遥测域名拦截 / 原厂时间接口失败）");
        } catch (e) {
        }
      }, 6000);
    };

    // ------------------------------------------------------------------
    // (a) 接管 out / err —— 这条治 Trying to get length of sound
    // ------------------------------------------------------------------
    // Emscripten 把 jslib 拼在 var out=... 之后，所以这里能拿到已赋值的 out。
    // 若某些情况下拿不到（作用域不同），交给下面的延迟重试。
    var wrapEmitter = function (fn) {
      if (typeof fn !== "function" || fn.__wbWrapped) {
        return fn;
      }
      var wrapped = function () {
        try {
          var text = pickText(arguments);
          if (text && isNoise(text)) {
            bump();
            return;
          }
        } catch (e) {
          // 过滤自身出错时宁可放行，绝不吞掉日志
        }
        return fn.apply(this, arguments);
      };
      wrapped.__wbWrapped = true;
      return wrapped;
    };

    var tryWrapEmitters = function () {
      var ok = false;

      try {
        if (typeof out !== "undefined" && typeof out === "function") {
          out = wrapEmitter(out);
          ok = true;
        }
      } catch (e) {
      }

      try {
        if (typeof err !== "undefined" && typeof err === "function") {
          err = wrapEmitter(err);
          ok = true;
        }
      } catch (e) {
      }

      // 也顺手接管 Module.print / printErr（部分 Unity 版本会走这里）
      try {
        if (g.Module && typeof g.Module === "object") {
          if (typeof g.Module.print === "function") {
            g.Module.print = wrapEmitter(g.Module.print);
          }
          if (typeof g.Module.printErr === "function") {
            g.Module.printErr = wrapEmitter(g.Module.printErr);
          }
        }
      } catch (e) {
      }

      if (ok) {
        state.out = true;
      }
      return ok;
    };

    // ------------------------------------------------------------------
    // (b) 包装 console.* —— 这条治 tmg-core 直接打的 21100 堆栈
    // ------------------------------------------------------------------
    var wrapLevel = function (consoleObj, level) {
      var original = consoleObj[level];
      if (typeof original !== "function") {
        return;
      }
      consoleObj[level] = function () {
        try {
          var text = pickText(arguments);
          if (text && isNoise(text)) {
            bump();
            return;
          }
        } catch (e) {
        }
        return original.apply(consoleObj, arguments);
      };
    };

    var levels = ["log", "info", "warn", "error", "debug"];
    for (var i = 0; i < levels.length; i++) {
      wrapLevel(g.console, levels[i]);
    }
    state.console = true;

    // ------------------------------------------------------------------
    // 立即接管一次；若此刻 out/err 还没就绪，最多重试 5 次（每 30ms）
    // ------------------------------------------------------------------
    var installEmitters = function () {
      if (tryWrapEmitters()) {
        return;
      }
      if (state.reruns >= 5) {
        return;
      }
      state.reruns++;
      g.setTimeout(installEmitters, 30);
    };

    installEmitters();

    try {
      g.console.log("[WebGL补丁v11] 控制台静音器已安装（out/err 接管=" +
        (state.out ? "是" : "待重试") + "，console 接管=是）");
    } catch (e) {
    }
  },

  // 导给 C# 的兜底入口（WebGLQuietGuardPatch.cs 在 SubsystemRegistration 调用）。
  // 除了二次确认（幂等），更重要的是让 Emscripten 的 DCE
  // 不会把上面这段当成"没人用"而删掉。
  WebGLQuietGuard_Install: function () {
    try {
      if (typeof WBQuietGuard === "function") {
        WBQuietGuard();
      }
    } catch (e) {
    }
  }
});
