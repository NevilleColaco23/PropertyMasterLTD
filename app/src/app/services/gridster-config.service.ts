import { GridsterConfig, GridsterItem } from 'angular-gridster2';

export class GridsterConfigService {
  /**
   * Get default gridster configuration
   */
  static getDefaultConfig(editMode: boolean = false): GridsterConfig {
    return {
      gridType: 'verticalFixed',  // columns fit the container width (no sideways scroll on tablets); rows keep fixedRowHeight
      compactType: 'compactUp',  // Automatically move widgets up to fill empty spaces
      margin: 8,  // Reduced to 8px for tighter spacing
      outerMargin: false,  // Remove outer margins for cleaner look
      outerMarginTop: 0,
      outerMarginRight: 0,
      outerMarginBottom: 0,
      outerMarginLeft: 0,
      useTransformPositioning: true,
      mobileBreakpoint: 600,
      minCols: 12,
      maxCols: 12,
      minRows: 1,
      maxRows: 100,
      maxItemCols: 12,
      minItemCols: 1,
      maxItemRows: 100,
      minItemRows: 1,
      maxItemArea: 2500,
      minItemArea: 1,
      defaultItemCols: 3,
      defaultItemRows: 2,
      fixedColWidth: 105,
      fixedRowHeight: 120,  // 150 made KPI cards and widgets oversized; 120 keeps them readable and compact
      keepFixedHeightInMobile: false,
      keepFixedWidthInMobile: false,
      scrollSensitivity: 10,
      scrollSpeed: 20,
      enableEmptyCellClick: false,
      enableEmptyCellContextMenu: false,
      enableEmptyCellDrop: false,
      enableEmptyCellDrag: false,
      enableOccupiedCellDrop: false,
      emptyCellDragMaxCols: 50,
      emptyCellDragMaxRows: 50,
      ignoreMarginInRow: false,
      draggable: {
        enabled: editMode,
        ignoreContentClass: 'gridster-item-content',
        ignoreContent: false,
        dragHandleClass: 'drag-handler',
        stop: undefined
      },
      resizable: {
        enabled: editMode,
        handles: {
          s: true,
          e: true,
          n: true,
          w: true,
          se: true,
          ne: true,
          sw: true,
          nw: true
        },
        stop: undefined
      },
      swap: false,
      pushItems: true,
      disablePushOnDrag: false,
      disablePushOnResize: false,
      pushDirections: { north: true, east: true, south: true, west: true },
      pushResizeItems: false,
      displayGrid: editMode ? 'always' : 'none',
      disableWindowResize: false,
      disableWarnings: false,
      scrollToNewItems: false
    };
  }

  /**
   * Convert widget configuration to gridster item
   */
  static toGridsterItem(widgetConfig: any): GridsterItem {
    return {
      x: widgetConfig.position?.x || 0,
      y: widgetConfig.position?.y || 0,
      cols: widgetConfig.position?.width || 3,
      rows: widgetConfig.position?.height || 2,
      ...widgetConfig
    };
  }

  /**
   * Convert gridster item to widget configuration
   */
  static toWidgetConfig(gridsterItem: any): any {
    return {
      widgetId: gridsterItem.widgetId,
      widgetType: gridsterItem.widgetType,
      position: {
        x: gridsterItem.x!,
        y: gridsterItem.y!,
        width: gridsterItem.cols!,
        height: gridsterItem.rows!
      },
      settings: gridsterItem.settings || {}
    };
  }
}
