import 'package:material_ui/material_ui.dart';

import '../repositories/demo_repository.dart';
import '../widgets/components.dart';

/// Development Demo credentials are checked by the isolated in-memory backend.
class DemoAuthScreen extends StatefulWidget {
  const DemoAuthScreen(this.repo, {super.key, this.initialMode = 'Sign in'});
  final DemoRepository repo;
  final String initialMode;
  @override
  State<DemoAuthScreen> createState() => _DemoAuthScreenState();
}

class _DemoAuthScreenState extends State<DemoAuthScreen> {
  final form = GlobalKey<FormState>();
  final name = TextEditingController(),
      email = TextEditingController(),
      phone = TextEditingController(),
      password = TextEditingController(),
      confirm = TextEditingController();
  late String mode;
  bool accepted = false, hidden = true;
  bool busy = false;
  @override
  void initState() {
    super.initState();
    mode = widget.initialMode;
    name.text = widget.repo.profile.name;
    email.text = widget.repo.profile.email;
    phone.text = widget.repo.profile.phone;
  }

  @override
  void dispose() {
    for (final c in [name, email, phone, password, confirm]) {
      c.clear();
      c.dispose();
    }
    super.dispose();
  }

  Future<void> submit() async {
    if (busy) return;
    if (!form.currentState!.validate()) return;
    if (mode == 'Recover access') {
      message(
        context,
        'SIMULATED recovery request only. No email, SMS or reset link was sent.',
      );
      return;
    }
    if (!accepted) {
      message(context, 'Confirm that this is a fictional local account.');
      return;
    }
    setState(() => busy = true);
    try {
      await widget.repo.enterDemoAccount(name.text, email.text, phone.text,
          password: password.text, create: mode == 'Create account');
      if (mounted) Navigator.pop(context, true);
    } on StateError {
      if (mounted) message(context, 'Demo sign-in could not be completed. Please retry.');
    } on Exception {
      if (mounted) message(context, 'Demo sign-in could not be completed. Please retry.');
    } finally {
      password.clear();
      confirm.clear();
      if (mounted) setState(() => busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => AppPage(
    title: 'Customer account · demo',
    children: [
      Image.asset('assets/branding/logo.png', height: 120),
      const Section(
        'Your next chapter awaits',
        subtitle: 'In-memory backend Demo account. Use fictional credentials only.',
      ),
      selectField(
        'Account action',
        mode,
        const ['Sign in', 'Create account', 'Recover access'],
        (v) => setState(() {
          mode = v;
          password.clear();
          confirm.clear();
        }),
      ),
      Form(
        key: form,
        child: Column(
          children: [
            if (mode == 'Create account')
              field(name, 'Display name', validator: DemoRepository.nameError),
            field(
              email,
              'Demo email',
              validator: (v) => DemoRepository.emailError(v, required: true),
              keyboard: TextInputType.emailAddress,
            ),
            if (mode != 'Recover access') ...[
              if (mode == 'Create account')
              field(
                phone,
                'Demo mobile number',
                validator: DemoRepository.phoneError,
                keyboard: TextInputType.phone,
              ),
              TextFormField(
                key: const ValueKey('demo-password'),
                controller: password,
                obscureText: hidden,
                enableSuggestions: false,
                autocorrect: false,
                decoration: InputDecoration(
                  labelText: 'Fictional demo password',
                  suffixIcon: IconButton(
                    tooltip: hidden
                        ? 'Show demo password'
                        : 'Hide demo password',
                    onPressed: () => setState(() => hidden = !hidden),
                    icon: Icon(
                      hidden
                          ? Icons.visibility_outlined
                          : Icons.visibility_off_outlined,
                    ),
                  ),
                ),
                validator: (v) => (v ?? '').length < 8
                    ? 'Use at least 8 fictional characters.'
                    : null,
              ),
              if (mode == 'Create account')
                Padding(
                  padding: const EdgeInsets.only(top: 12),
                  child: TextFormField(
                    controller: confirm,
                    obscureText: true,
                    decoration: const InputDecoration(
                      labelText: 'Confirm fictional password',
                    ),
                    validator: (v) =>
                        v != password.text ? 'The entries do not match.' : null,
                  ),
                ),
              CheckboxListTile(
                contentPadding: EdgeInsets.zero,
                title: const Text(
                  'I understand this account exists only in backend memory.',
                ),
                value: accepted,
                onChanged: (v) => setState(() => accepted = v ?? false),
              ),
            ],
            const SizedBox(height: 14),
            FilledButton(
              onPressed: busy ? null : submit,
              child: Text(
                busy ? 'Entering demo account...' : mode == 'Recover access'
                    ? 'Simulate recovery request'
                    : mode == 'Create account' ? 'Create Demo account' : 'Sign in to Demo account',
              ),
            ),
          ],
        ),
      ),
      const Text(
        'No Firebase, phone OTP or email delivery. The backend holds this fictional account and session in memory until restart. Staff sign-in stays separate.',
      ),
    ],
  );
}
