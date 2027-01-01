shader_type canvas_item;

// One face of a playing card: a rounded rectangle with an optional rim around it and an optional
// lattice printed inside. Both faces of a card are drawn with it - the coloured front sets no rim
// and no lattice, the back sets both - so the two are the same silhouette however they are lit and
// a card turning over never changes shape halfway through.
//
// Everything here is measured in the node's own pixels, which only holds while the node is left
// unscaled - size a card through u_size instead. The turn scales the card's pivot rather than the
// rectangle, so the rounding and the rim stay the width they were authored at.
uniform vec2 u_size = vec2(160.0, 224.0);
uniform float u_radius = 18.0;
uniform vec4 u_body : source_color = vec4(1.0);
uniform vec4 u_rim : source_color = vec4(1.0);
uniform float u_rim_width = 0.0;

// The lattice printed across the back. Its pitch and line width are pixel widths, so a bigger card
// carries more of the same pattern rather than a stretched one.
uniform float u_lattice = 0.0;
uniform vec4 u_lattice_color : source_color = vec4(1.0);
uniform float u_lattice_pitch = 30.0;
uniform float u_lattice_width = 5.0;

// The shade band the rest of the game's surfaces carry, in the same direction: the light comes from
// the top-left, so a card darkens towards its bottom-right edge.
uniform float u_shade_width = 6.0;

// The landing splash, shared with PlatformSurface down to the uniform names, so PlatformSplash
// drives either one.
uniform float u_aspect_ratio = 1.0;
uniform float u_timer = -10.0;
uniform vec2 u_contact_pos = vec2(0.5, 0.5);
uniform float propagation_speed = 1.0;
uniform float darkness = 0.92;

// How much of the colour survives against the shaded edge.
const float SHADE_NEAR = 0.86;

// The shader's own fade term, kept in step with PlatformSplash: how much of the darkening the
// splash gives back per second.
const float SPLASH_FADE_RATE = 0.06;

const float INV_SQRT2 = 0.70710678;

varying vec4 vertex_modulate;

void vertex() {
  vertex_modulate = COLOR;
}

// Negative inside the shape, zero on its outline. Measured from the centre, so the two rounded
// rectangles a card is made of - the card and the panel inside its rim - differ by nothing but
// their half size.
float rounded_rect(vec2 p, vec2 half_size, float radius) {
  vec2 inner = max(half_size - vec2(radius), vec2(0.0));
  vec2 d = abs(p) - inner;
  return min(max(d.x, d.y), 0.0) + length(max(d, vec2(0.0))) - radius;
}

// The diamond lattice on the back, as two families of lines forty-five degrees apart. Both are
// measured in the rotated frame, which is what makes them meet at right angles rather than at
// whatever angle the card's own proportions would impose.
float lattice_coverage(vec2 p, float aa) {
  vec2 q = vec2(p.x + p.y, p.x - p.y) * INV_SQRT2 / max(u_lattice_pitch, 0.001);
  vec2 f = abs(fract(q) - 0.5) * u_lattice_pitch * INV_SQRT2;
  float d = min(f.x, f.y) - (u_lattice_width * 0.5);
  return 1.0 - smoothstep(-aa, aa, d);
}

// The expanding disc a landing leaves behind, in screen space: darkened inside, untouched outside,
// brightening back to nothing at a fixed rate.
float splash_brightness(vec2 screen_uv) {
  vec2 squash = vec2(1.0, u_aspect_ratio);
  vec2 here = (screen_uv - vec2(0.0, 0.5)) * squash;
  vec2 contact = (u_contact_pos - vec2(0.0, 0.5)) * squash;
  if (length(here - contact) < propagation_speed * u_timer) {
    return min(1.0, darkness + SPLASH_FADE_RATE * u_timer);
  }
  return 1.0;
}

void fragment() {
  vec2 half_size = u_size * 0.5;
  vec2 p = (UV - vec2(0.5)) * u_size;

  float card = rounded_rect(p, half_size, u_radius);
  float panel = rounded_rect(p, half_size - vec2(u_rim_width), max(u_radius - u_rim_width, 1.0));

  float aa = max(fwidth(card), 0.0001) * 0.5;
  float coverage = 1.0 - smoothstep(-aa, aa, card);
  float inside_panel = 1.0 - smoothstep(-aa, aa, panel);

  vec3 color = mix(u_rim.rgb, u_body.rgb, inside_panel);
  color = mix(color, u_lattice_color.rgb, u_lattice * inside_panel * lattice_coverage(p, aa));

  // Only the sides the light leaves dark carry the band, which is the bottom-right half of the
  // outline: how much of it a point sees is how far its own outward direction points that way.
  vec2 outward = normalize(p / max(half_size, vec2(1.0)));
  float facing = clamp((outward.x + outward.y) * INV_SQRT2, 0.0, 1.0);
  float at_edge = smoothstep(-u_shade_width, 0.0, card);
  color *= mix(1.0, SHADE_NEAR, at_edge * facing);

  COLOR = vec4(color * splash_brightness(SCREEN_UV), vertex_modulate.a * coverage);
}
