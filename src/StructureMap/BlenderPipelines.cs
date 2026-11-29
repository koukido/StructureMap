using StructureMap.Core;

namespace StructureMap;

internal static class BlenderPipelines
{
    private const string CyclesSampling = "https://docs.blender.org/manual/en/5.3/render/cycles/render_settings/sampling.html";
    private const string CyclesPaths = "https://docs.blender.org/manual/en/5.3/render/cycles/render_settings/light_paths.html";
    private const string CyclesScheduling = "https://developer.blender.org/docs/features/cycles/kernel_scheduling/";
    private const string EeveeDeferred = "https://developer.blender.org/docs/features/eevee/pipelines/deferred/";
    private const string EeveeModules = "https://developer.blender.org/docs/features/eevee/modules/pipeline/";
    private const string EeveeLimits = "https://docs.blender.org/manual/en/latest/render/eevee/limitations/limitations.html";
    private static PipelineStage N(string title,string detail,string notes,PipelineSheet? child=null) =>
        new(title,detail,notes,NodeKind.Process,child);
    private static PipelineSheet P(string title,string notes,params PipelineStage[] stages) => new(title,notes,stages);
    private static PipelineStage Input(string detail) => new("场景输入",detail,
        "对比时固定帧、相机、分辨率、世界环境、曝光和显示变换。视口材质预览可能采用独立的 HDRI，不能与开启场景灯光／世界的渲染视口混为一谈。",
        NodeKind.Resource);
    private static PipelineStage Output(string detail,string notes) => new("显示或写入结果",detail,notes,NodeKind.Storage);

    internal static readonly PipelineSheet Cycles = P("Cycles｜路径追踪总览","节点右上的「子图 ›」可双击进入。这里只对照技术分工，而非实际源码线程顺序。",
        Input("几何、实例、BSDF、灯光、世界、相机与取样设置"),
        N("准备场景与加速结构","同步场景 → 构建或更新 BVH → 准备设备数据",
            "CPU 或受支持 GPU 执行 Cycles。BVH 用包围体层次减少射线测试，不是相机深度贴图。",
            P("Cycles｜场景与加速结构","输入是场景，输出是设备可访问的几何、材质和光源数据。",
                N("求值场景","解析帧、变形、实例与世界；同步表面和体积","修改相机、材料或几何可能触发不同范围的重算。"),
                N("准备光源","灯光、可发光表面、世界采样数据","可使用 Light Tree 改善光源选择；它不是最终光照缓存。"),
                N("构建／更新 BVH","空间包围盒分层过滤，再求三角形等图元交点","未过相机裁剪以外的物体仍可能参与阴影和二次交点。"),
                N("分配任务并绑定资源","CPU 并行像素／样本；GPU 按阶段推进大量路径",
                    "CPU 与 GPU 可以采样同一套光路，调度方式不同。阶段节点不等于一条专属线程。"+CyclesScheduling,
                    P("Cycles｜CPU 与 GPU 调度","分工图，不是让每个流程框占用一条线程。",
                        N("CPU 工作者","对像素和样本分派并行工作，每个任务推进一条路径","CPU 线程设置控制参与计算的线程数量。"),
                        N("GPU 波前队列","把求交、材质着色、阴影等工作拆成不同内核","同时追踪多条路径；按阶段或材质筛选，使同批 GPU 线程执行相近指令。"),
                        N("路径状态与缓冲","保存交点、采样状态和路径贡献；结果回到像素样本","分批调度不改变路径追踪的目标，而是减少执行分歧。"+CyclesScheduling))))),
        N("积分器追踪光路","相机射线 → 表面求交 → 直接可见性和多跳贡献",
            "从相机向场景采样；每个样本可包含多个不同类型的反弹。"+CyclesPaths,
            P("Cycles｜一次像素样本如何产生","一个样本并非一张独立深度图。下列步骤可在后续交点反复执行。",
                N("生成相机射线","在像素范围采样；光圈、快门使起点／时间变化","透视、正交、景深和运动模糊会影响相机射线。"),
                N("求交与材质取值","取最近命中；计算交点、UV、法线及 BSDF","未命中按世界方向采样；命中自发光表面可累加发光项。"),
                N("直接光","采样灯光并发可见性射线；可见才贡献直接照明","阴影是遮挡使直接光减少；后续间接光仍可照亮这个表面。"),
                N("产生后续射线","按漫反射、镜面或透射等分布采样新的方向","用路径权重累积能量；镜面／折射可命中画面外几何。",
                    P("Cycles｜后续射线和终止","反弹预算控制每条路径还能走多远，并不等于反射对象复制。",
                        N("漫反射","按表面散射分布采样；另一面可贡献反弹光","以地板把窗光带入背光墙面为例，针对路径输运而非把影子整体提亮。"),
                        N("镜面与透射","反射或折射后继续世界空间求交","粗糙表面采样分布更宽；玻璃的透射路径可受反弹限制。"),
                        N("限制、终止与权重","分类反弹上限；俄罗斯轮盘可提前结束低贡献路径","达到上限、逃逸或采样终止后，将可用贡献返回当前像素。"+CyclesPaths))),
                N("合计本条路径贡献","直接光、反弹、表面发光和世界光按权重累计","实际实现不会对每条可能的光路穷举。"))),
        N("累积样本与降噪","线性累积 → 自适应采样（可选）→ 降噪（可选）",CyclesSampling,
            P("Cycles｜样本、噪声和过滤","最终帧与视口可用不同预算，但仍是同一个积分框架。",
                N("像素滤波与累积","多个像素样本合成场景线性颜色","更多样本通常降低随机噪声，但增加耗时。"),
                N("自适应阈值／上限","达到噪声目标、采样上限或时间限制就停止","关键照明路径难以命中时，样本不足会让暗部或反光不稳定。"),
                N("可选降噪","可使用颜色、反照率和法线辅助降噪","降噪是估计，不替代光路；反照率和法线用于保边。"))),
        Output("Combined／启用的通道 → 合成、显示变换或文件",
            "Combined 可供查看或合成；深度、法线、漫反射等通道需相应设置。Cycles 可在 Rendered 视口渐进显示，也可最终出帧。"));

    internal static readonly PipelineSheet Eevee = P("EEVEE｜实时光栅总览","节点右上的「子图 ›」可双击进入。这里以现代 EEVEE 的不透明主路径为主。",
        Input("几何、实例、材质树、灯光、世界、相机与探针"),
        N("整理视图与绘制通道","按几何与材质准备 Deferred、Forward、Shadow、Volume",
            "对象可能参与多种通道，例如同时参与不透明主视图和阴影绘制。各视图各有深度和临时缓冲。"+EeveeModules,
            P("EEVEE｜CPU 提交与 GPU 执行","模块、绘制通道与 GPU 执行是三个层次；不对应一框一线程。",
                N("同步场景","收集物体实例、几何类型、材质与灯光","管理帧内需要的相机、探针等视图和缓冲区。"),
                N("挂接绘制通道","同一个网格可挂接深度、材质、阴影等通道","核对材质管线和顶点／片元着色的组合。"+EeveeModules),
                N("GPU 绘制与计算","提交画面依赖的绘制和计算；片元、像素等并行","例如光照要等深度及 G-buffer 就绪后读取，不是所有 Pass 同时启动。"))),
        N("不透明可见性与材质","深度预通道 → 可见表面求材质 → 写 G-buffer",EeveeDeferred,
            P("EEVEE｜深度与 G-buffer","这张深度属于相机视图，不是灯光视图的阴影深度。",
                N("深度预通道","投影、光栅和深度测试确定可见面","用于减少后续材质阶段的无效工作。"),
                N("材质求值","以可见面的顶点插值、UV、纹理和材质树求值","材质结果包含法线及用于照明求值的闭包；不是直接把纹理当最终颜色。"),
                N("按像素写 G-buffer","用头信息描述闭包；按需写法线／闭包等缓冲","布局可随像素材质而变化。特殊透射可使用额外的延迟层。"+EeveeDeferred),
                N("送入光照阶段","直接光与间接光用各自输入求值","G-buffer 减少重复材质计算，但不是任意完整的场景几何副本。"))),
        N("解算直接光与间接光","直接：灯光、阴影；间接：世界、探针、可选屏幕追踪",
            "一个表面可同时接受直接光和近似间接光；投影与表面受光不是同一道判断。",
            P("EEVEE｜直接／间接光","两类解算是不同输入，以下按阅读顺序列出，并不表示二者必须串行。",
                N("灯光与材质响应","按灯光方向、强度、衰减和材质闭包算直接贡献","表面朝向和粗糙度影响被照亮及高光；这些并不会因为能投影而自动正确。"),
                N("阴影可见性","从灯光看遮挡；灯光空间深度供采样","虚拟阴影贴图、软阴影采样、偏移决定边缘和漏光；不是把自己的相机深度直接拿去当灯光深度。"),
                N("近似反射与间接照明","世界／探针填充，启用时可追踪屏幕深度","有覆盖时可以用探针补屏幕外信息；不等于遍历完整场景几何。"+EeveeLimits,
                    P("EEVEE｜探针与屏幕追踪","探针是局部或环境照明记录；屏幕空间数据只是当前视图的近似。",
                        N("体积光照探针","在空间位置存储间接漫射照明","适合在墙面或暗处近似重用环境及反弹光；结果受捕获、布点和更新影响。"),
                        N("球形／平面探针","为材质的反射方向提供附近或平面的采样资料","球形覆盖和视差可能不精确；平面探针适用于特殊近似。"),
                        N("屏幕深度求交","沿反射／透射方向在相机深度信息里找候选命中","看不到画面外或被遮挡表面；厚度、屏幕边缘和透明材质都可能出错。"),
                        N("组合与回退","按材质、可用数据和质量设置组合间接贡献","数据不足时表现取决于探针和世界。并非所有路径都能重现 Cycles。"))),
                N("着色合成","依材质合并直接、间接与选用的次表面贡献","可由专门通道处理次表面扩散再组合。"+EeveeDeferred))),
        N("透明、体积与整合","透明／透射、雾体积分并非都在不透明通道处理",
            "前向混合、抖动透明或分层透射按材质设置选择；体积另有光照和沿视线积分，并和场景颜色组合。"+EeveeModules,
            P("EEVEE｜透明与体积","不是所有材质都共享同一套延迟 G-buffer。",
                N("透明材质分路","按材质模式选混合、抖动、透射层等","颜色和可见性表示不同，影响后续反射能看到什么。"),
                N("体积采集与积分","注入体积密度和光照；沿视线计算透射／散射","现代 EEVEE 的体积近似有适用范围，不等同于任意多次散射。"),
                N("整合进画面","按相机可见性和对应通道得到合成色","必要时再送入景深、运动模糊等处理。"))),
        Output("视口更新或最终输出 → 采样累积、后处理及颜色显示",
            "实时视口追求连续反馈，离屏最终帧可提高质量设置；没有因为写文件就自动切到 Cycles。"));
}
