@Component
export struct SelectionRegionIcon {
  @Prop color: ResourceColor = Color.Black;

  build() {
    Shape() {
      // Same cubic path, stroke and dash pattern as Windows SelectionPalette.
      Path({ commands: 'M5 22 C24 31 34 8 19 4 C2 -1 -1 16 10 22 C15 25 20 20 15 17' })
        .fill(Color.Transparent).stroke(this.color).strokeWidth(1.5)
        .strokeDashArray([2, 1]).strokeLineCap(LineCapStyle.Round)
    }.viewPort({ x: 0, y: 0, width: 30, height: 30 }).width(24).height(24).hitTestBehavior(HitTestMode.None)
  }
}
