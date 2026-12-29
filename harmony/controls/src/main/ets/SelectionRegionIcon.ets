@Component
export struct SelectionRegionIcon {
  @Prop lasso: boolean = false;
  @Prop color: ResourceColor = Color.Black;

  build() {
    Path({ commands: this.lasso ?
      'M9 18 C5 18 3 15 3 11 C3 7 7 4 12 3 C16 2 20 5 20 10 C20 14 16 18 11 17 C8 17 7 19 8 21' :
      'M4 4 L19 4 L19 19 L4 19 Z' })
      .width(23).height(23).fill(Color.Transparent).stroke(this.color).strokeWidth(1.6)
      .strokeDashArray([2.7, 2.1]).hitTestBehavior(HitTestMode.None)
  }
}
