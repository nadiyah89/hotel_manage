import 'package:material_ui/material_ui.dart';

import '../models/customer_models.dart';
import '../theme/brand_theme.dart';

Future<T?> openPage<T>(BuildContext context, Widget page) =>
    Navigator.of(context).push<T>(MaterialPageRoute(builder: (_) => page));
void message(BuildContext context, String text) =>
    ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(text)));

class DemoBanner extends StatelessWidget {
  const DemoBanner({super.key});
  @override
  Widget build(BuildContext context) => Container(
    width: double.infinity,
    color: Brand.stone,
    padding: const EdgeInsets.all(10),
    child: const Text(
      'DEVELOPMENT DEMO · No real bookings, payments or messages',
      textAlign: TextAlign.center,
      style: TextStyle(
        fontSize: 11,
        color: Brand.wine,
        fontWeight: FontWeight.w600,
      ),
    ),
  );
}

class AppPage extends StatelessWidget {
  const AppPage({
    super.key,
    required this.title,
    required this.children,
    this.actions = const [],
    this.footer,
  });
  final String title;
  final List<Widget> children, actions;
  final Widget? footer;
  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: Text(title), actions: actions),
    bottomNavigationBar: footer,
    body: SafeArea(
      child: Column(
        children: [
          const DemoBanner(),
          Expanded(
            child: Align(
              alignment: Alignment.topCenter,
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 650),
                child: ListView(
                  keyboardDismissBehavior:
                      ScrollViewKeyboardDismissBehavior.onDrag,
                  padding: const EdgeInsets.all(18),
                  children: children,
                ),
              ),
            ),
          ),
        ],
      ),
    ),
  );
}

class Section extends StatelessWidget {
  const Section(this.title, {super.key, this.subtitle});
  final String title;
  final String? subtitle;
  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.only(top: 18, bottom: 12),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(title, style: Theme.of(context).textTheme.titleLarge),
        if (subtitle != null)
          Padding(
            padding: const EdgeInsets.only(top: 6),
            child: Text(subtitle!),
          ),
      ],
    ),
  );
}

class InfoCard extends StatelessWidget {
  const InfoCard({super.key, required this.children});
  final List<Widget> children;
  @override
  Widget build(BuildContext context) => Card(
    child: Padding(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: children,
      ),
    ),
  );
}

class LocalPhoto extends StatelessWidget {
  const LocalPhoto(this.asset, {super.key, this.height = 180});
  final String asset;
  final double height;
  @override
  Widget build(BuildContext context) => ClipRRect(
    borderRadius: BorderRadius.circular(14),
    child: Image.asset(
      asset,
      height: height,
      width: double.infinity,
      fit: BoxFit.cover,
      errorBuilder: (_, _, _) => Container(
        height: height,
        color: Brand.stone,
        padding: const EdgeInsets.all(24),
        child: Image.asset('assets/branding/logo.png', fit: BoxFit.contain),
      ),
    ),
  );
}

class CountControl extends StatelessWidget {
  const CountControl(
    this.label,
    this.value,
    this.onChanged, {
    super.key,
    this.minimum = 0,
    this.maximum = 20,
  });
  final String label;
  final int value, minimum, maximum;
  final ValueChanged<int> onChanged;
  @override
  Widget build(BuildContext context) => Row(
    children: [
      Expanded(child: Text(label)),
      IconButton(
        tooltip: 'Decrease $label',
        onPressed: value > minimum ? () => onChanged(value - 1) : null,
        icon: const Icon(Icons.remove_circle_outline),
      ),
      Text('$value'),
      IconButton(
        tooltip: 'Increase $label',
        onPressed: value < maximum ? () => onChanged(value + 1) : null,
        icon: const Icon(Icons.add_circle_outline),
      ),
    ],
  );
}

class PriceSummary extends StatelessWidget {
  const PriceSummary(this.quote, {super.key});
  final DemoQuote quote;
  @override
  Widget build(BuildContext context) => InfoCard(
    children: [
      const Text(
        'DEMO pricing · INR · taxes exclusive',
        style: TextStyle(fontWeight: FontWeight.bold),
      ),
      const SizedBox(height: 8),
      for (final l in quote.lines)
        Padding(
          padding: const EdgeInsets.symmetric(vertical: 5),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                '${l.title}: ${l.requestOnly ? 'Request only · excluded' : money(l.base)}',
              ),
              if (!l.requestOnly)
                Text(
                  'Demo GST ${(l.taxBps / 100).toStringAsFixed(0)}%: ${money(l.tax)}',
                  style: const TextStyle(fontSize: 12),
                ),
              if (l.notes.isNotEmpty) Text(l.notes),
            ],
          ),
        ),
      const Divider(),
      Text('Subtotal: ${money(quote.subtotal)}'),
      if (quote.interState)
        Text('IGST: ${money(quote.igst)}')
      else ...[
        Text('CGST: ${money(quote.cgst)}'),
        Text('SGST: ${money(quote.sgst)}'),
      ],
      const Text('Customer platform fee: ₹0.00'),
      Text(
        'Demo total: ${money(quote.total)}',
        style: const TextStyle(
          fontWeight: FontWeight.bold,
          fontSize: 19,
          color: Brand.wine,
        ),
      ),
      const Text(
        'Illustrative configured tax examples only. Not a checkout quote or tax invoice.',
        style: TextStyle(fontSize: 11),
      ),
    ],
  );
}

Widget field(
  TextEditingController controller,
  String label, {
  String? Function(String?)? validator,
  TextInputType? keyboard,
  int lines = 1,
}) => Padding(
  padding: const EdgeInsets.only(bottom: 12),
  child: TextFormField(
    controller: controller,
    decoration: InputDecoration(labelText: label),
    validator: validator,
    keyboardType: keyboard,
    maxLines: lines,
  ),
);
Widget selectField(
  String label,
  String value,
  List<String> options,
  ValueChanged<String> onChanged,
) => Padding(
  padding: const EdgeInsets.only(bottom: 12),
  child: DropdownButtonFormField<String>(
    key: ValueKey('$label-$value'),
    initialValue: value,
    isExpanded: true,
    decoration: InputDecoration(labelText: label),
    items: [
      for (final o in options)
        DropdownMenuItem(
          value: o,
          child: Text(o, overflow: TextOverflow.ellipsis),
        ),
    ],
    onChanged: (v) {
      if (v != null) onChanged(v);
    },
  ),
);
String? requiredText(String? value) =>
    (value ?? '').trim().isEmpty ? 'This field is required.' : null;

Future<DateTime?> pickDateTime(
  BuildContext context, {
  DateTime? initial,
}) async {
  final now = DateTime.now();
  final date = await showDatePicker(
    context: context,
    initialDate: initial ?? now,
    firstDate: day(now),
    lastDate: day(now).add(const Duration(days: 365)),
  );
  if (date == null || !context.mounted) return null;
  final time = await showTimePicker(
    context: context,
    initialTime: TimeOfDay.fromDateTime(
      initial ?? now.add(const Duration(hours: 2)),
    ),
  );
  return time == null
      ? null
      : DateTime(date.year, date.month, date.day, time.hour, time.minute);
}
