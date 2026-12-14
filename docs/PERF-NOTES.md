
## 卡顿优化记录（14:10）
- 空闲 CPU：97% → 99%（同 CPU 下帧率 9fps → 21fps）
- viz 10.6ms → 4.2ms（缓存命中改 CompositingMode.SourceCopy）
- stage 114ms → 17ms（3D 环离屏缓存 + hover 描边分层 + 4° 重画阈值）
- 剩余 stage 15ms 定位到「每日推荐」9 张封面条（每张 DrawCoverFill ~1.5ms），
  需要同样上离屏缓存；改动在 PaintHome，和 3D 环同一函数，需与另一会话协调。
- Pen2.Ellipsis 已加结果缓存（MeasureString 太贵），但对 stage 影响 <1ms。
