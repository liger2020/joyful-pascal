package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.FlowRowScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Slider
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchColors
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary

/**
 * Shared dark-glass Compose primitives for Studio workspace feature cards.
 */
@Composable
fun StudioSectionCard(
  modifier: Modifier = Modifier,
  containerColor: Color = GlassCardBg,
  borderColor: Color = MintAccent.copy(alpha = 0.30f),
  cornerRadius: Dp = 14.dp,
  contentPadding: Dp = 12.dp,
  contentSpacing: Dp = 8.dp,
  content: @Composable ColumnScope.() -> Unit
) {
  Surface(
    color = containerColor,
    shape = RoundedCornerShape(cornerRadius),
    border = BorderStroke(1.dp, borderColor),
    modifier = modifier.fillMaxWidth()
  ) {
    Column(
      modifier = Modifier
        .fillMaxWidth()
        .padding(contentPadding),
      verticalArrangement = Arrangement.spacedBy(contentSpacing),
      content = content
    )
  }
}

@Composable
fun StudioCardHeader(
  title: String,
  modifier: Modifier = Modifier,
  subtitle: String? = null,
  titleColor: Color = MintAccent,
  subtitleColor: Color = TextMuted,
  titleFontSize: TextUnit = 13.sp,
  titleFontWeight: FontWeight = FontWeight.Bold,
  subtitleFontSize: TextUnit = 11.sp,
  subtitleFontWeight: FontWeight = FontWeight.Normal,
  subtitleMaxLines: Int = Int.MAX_VALUE,
  trailing: (@Composable () -> Unit)? = null
) {
  Row(
    modifier = modifier.fillMaxWidth(),
    horizontalArrangement = Arrangement.SpaceBetween,
    verticalAlignment = Alignment.CenterVertically
  ) {
    Column(modifier = Modifier.weight(1f)) {
      Text(
        text = title,
        color = titleColor,
        fontSize = titleFontSize,
        fontWeight = titleFontWeight
      )
      if (subtitle != null) {
        Text(
          text = subtitle,
          color = subtitleColor,
          fontSize = subtitleFontSize,
          fontWeight = subtitleFontWeight,
          maxLines = subtitleMaxLines,
          overflow = if (subtitleMaxLines == 1) TextOverflow.Ellipsis else TextOverflow.Clip
        )
      }
    }
    if (trailing != null) {
      trailing()
    }
  }
}

@Composable
fun StudioCollapsibleCardHeader(
  title: String,
  subtitle: String,
  expanded: Boolean,
  onToggleExpanded: () -> Unit,
  modifier: Modifier = Modifier,
  titleColor: Color = MintAccent,
  subtitleColor: Color = TextMuted,
  titleFontSize: TextUnit = 13.5.sp,
  titleFontWeight: FontWeight = FontWeight.SemiBold
) {
  StudioCardHeader(
    title = title,
    subtitle = subtitle,
    titleColor = titleColor,
    subtitleColor = subtitleColor,
    titleFontSize = titleFontSize,
    titleFontWeight = titleFontWeight,
    modifier = modifier,
    trailing = {
      TextButton(onClick = onToggleExpanded) {
        Text(if (expanded) "Hide" else "Open", fontSize = 12.sp, color = MintAccent)
      }
    }
  )
}

@Composable
fun StudioToggleRow(
  title: String,
  checked: Boolean,
  onCheckedChange: (Boolean) -> Unit,
  modifier: Modifier = Modifier,
  subtitle: String? = null,
  titleColor: Color = TextPrimary,
  subtitleColor: Color = TextMuted,
  titleFontSize: TextUnit = 11.5.sp,
  titleFontWeight: FontWeight = FontWeight.Normal,
  subtitleFontSize: TextUnit = 10.5.sp,
  enforceMinTouchTarget: Boolean = false,
  switchContentDescription: String? = null,
  switchColors: SwitchColors = SwitchDefaults.colors()
) {
  val rowModifier = if (enforceMinTouchTarget) {
    modifier
      .fillMaxWidth()
      .defaultMinSize(minHeight = 48.dp)
  } else {
    modifier.fillMaxWidth()
  }
  var switchModifier: Modifier = Modifier
  if (switchContentDescription != null) {
    switchModifier = switchModifier
      .defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
      .semantics { contentDescription = switchContentDescription }
  }
  Row(
    modifier = rowModifier,
    horizontalArrangement = Arrangement.SpaceBetween,
    verticalAlignment = Alignment.CenterVertically
  ) {
    if (subtitle != null) {
      Column(modifier = Modifier.weight(1f)) {
        Text(
          text = title,
          color = titleColor,
          fontSize = titleFontSize,
          fontWeight = titleFontWeight
        )
        Text(
          text = subtitle,
          color = subtitleColor,
          fontSize = subtitleFontSize
        )
      }
    } else {
      Text(
        text = title,
        color = titleColor,
        fontSize = titleFontSize,
        fontWeight = titleFontWeight,
        modifier = Modifier.weight(1f)
      )
    }
    Spacer(modifier = Modifier.width(8.dp))
    Switch(
      checked = checked,
      onCheckedChange = onCheckedChange,
      modifier = switchModifier,
      colors = switchColors
    )
  }
}

@Composable
fun StudioSliderRow(
  label: String,
  value: Float,
  onValueChange: (Float) -> Unit,
  modifier: Modifier = Modifier,
  valueText: String? = null,
  valueRange: ClosedFloatingPointRange<Float> = 0f..1f,
  labelFontSize: TextUnit = 11.5.sp,
  labelFontWeight: FontWeight = FontWeight.Normal,
  valueFontSize: TextUnit = 11.sp,
  valueFontWeight: FontWeight = FontWeight.Normal
) {
  val safeValue = if (value.isFinite()) {
    value.coerceIn(valueRange.start, valueRange.endInclusive)
  } else {
    valueRange.start
  }
  Column(
    modifier = modifier.fillMaxWidth(),
    verticalArrangement = Arrangement.spacedBy(2.dp)
  ) {
    if (valueText != null) {
      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween
      ) {
        Text(label, fontSize = labelFontSize, fontWeight = labelFontWeight, color = TextPrimary)
        Text(valueText, fontSize = valueFontSize, fontWeight = valueFontWeight, color = MintAccent)
      }
    } else {
      Text(label, fontSize = labelFontSize, fontWeight = labelFontWeight, color = TextPrimary)
    }
    Slider(
      value = safeValue,
      onValueChange = onValueChange,
      valueRange = valueRange
    )
  }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun StudioChipGroup(
  modifier: Modifier = Modifier,
  label: String? = null,
  labelColor: Color = TextMuted,
  labelFontSize: TextUnit = 11.5.sp,
  labelFontWeight: FontWeight = FontWeight.Normal,
  horizontalSpacing: Dp = 6.dp,
  verticalSpacing: Dp = 4.dp,
  content: @Composable FlowRowScope.() -> Unit
) {
  if (label != null) {
    Text(
      text = label,
      color = labelColor,
      fontSize = labelFontSize,
      fontWeight = labelFontWeight
    )
  }
  FlowRow(
    modifier = modifier.fillMaxWidth(),
    horizontalArrangement = Arrangement.spacedBy(horizontalSpacing),
    verticalArrangement = Arrangement.spacedBy(verticalSpacing),
    content = content
  )
}

@Composable
fun StudioFilterChip(
  label: String,
  selected: Boolean,
  onClick: () -> Unit,
  modifier: Modifier = Modifier,
  fontSize: TextUnit = 11.sp,
  semanticsDescription: String? = null,
  enforceMinTouchTarget: Boolean = true,
  minWidth: Dp = Dp.Unspecified,
  selectedContainerColor: Color? = RoyalBlue,
  selectedLabelColor: Color? = Color.White
) {
  var chipModifier = modifier
  if (enforceMinTouchTarget) {
    chipModifier = chipModifier.defaultMinSize(minWidth = minWidth, minHeight = 48.dp)
  }
  if (semanticsDescription != null) {
    chipModifier = chipModifier.semantics { contentDescription = semanticsDescription }
  }
  val colors = if (selectedContainerColor != null && selectedLabelColor != null) {
    FilterChipDefaults.filterChipColors(
      selectedContainerColor = selectedContainerColor,
      selectedLabelColor = selectedLabelColor
    )
  } else {
    FilterChipDefaults.filterChipColors()
  }
  FilterChip(
    selected = selected,
    onClick = onClick,
    label = { Text(label, fontSize = fontSize) },
    modifier = chipModifier,
    colors = colors
  )
}

@Composable
fun StudioInsetPanel(
  modifier: Modifier = Modifier,
  containerColor: Color = Color(0xFF0B1120),
  borderColor: Color? = Color.White.copy(alpha = 0.1f),
  cornerRadius: Dp = 10.dp,
  contentPadding: PaddingValues = PaddingValues(10.dp),
  contentSpacing: Dp = 4.dp,
  content: @Composable ColumnScope.() -> Unit
) {
  Surface(
    color = containerColor,
    shape = RoundedCornerShape(cornerRadius),
    border = borderColor?.let { BorderStroke(1.dp, it) },
    modifier = modifier.fillMaxWidth()
  ) {
    Column(
      modifier = Modifier
        .fillMaxWidth()
        .padding(contentPadding),
      verticalArrangement = Arrangement.spacedBy(contentSpacing),
      content = content
    )
  }
}
