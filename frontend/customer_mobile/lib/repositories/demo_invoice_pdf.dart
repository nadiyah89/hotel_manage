import 'package:flutter/services.dart';
import 'package:pdf/pdf.dart';
import 'package:pdf/widgets.dart' as pw;

import '../models/demo_invoice.dart';

/// Presentation of the immutable demo snapshot; no prices or booking state change.
class DemoInvoicePdf {
  const DemoInvoicePdf();

  Future<Uint8List> generate(DemoInvoice invoice) async {
    final logoData = await rootBundle.load('assets/branding/logo.png');
    final regularData = await rootBundle.load('assets/fonts/Lato-Regular.ttf');
    final boldData = await rootBundle.load('assets/fonts/Lato-Bold.ttf');
    final regular = pw.Font.ttf(regularData);
    final bold = pw.Font.ttf(boldData);
    final logo = pw.MemoryImage(
      logoData.buffer.asUint8List(
        logoData.offsetInBytes,
        logoData.lengthInBytes,
      ),
    );
    final wine = PdfColor.fromHex('#681027');
    final gold = PdfColor.fromHex('#B68B48');
    final beige = PdfColor.fromHex('#F3ECE1');
    final rule = PdfColor.fromHex('#E5D0BA');
    final muted = PdfColor.fromHex('#6F655D');
    final green = PdfColor.fromHex('#198754');
    final theme = pw.ThemeData.withFont(base: regular, bold: bold);
    final invoiceTheme = theme.copyWith(
      defaultTextStyle: theme.defaultTextStyle.copyWith(fontSize: 9),
    );
    final document = pw.Document(
      title: invoice.number,
      author: 'SharannOS local customer demo',
      subject: DemoInvoice.disclaimer,
      theme: invoiceTheme,
    );

    pw.Widget detail(String label, String value) => pw.Padding(
      padding: const pw.EdgeInsets.only(bottom: 5),
      child: pw.Text(
        '$label: ${value.trim().isEmpty ? 'Not supplied' : value}',
      ),
    );
    pw.Widget section(String text) => pw.Padding(
      padding: const pw.EdgeInsets.only(bottom: 7),
      child: pw.Text(
        text,
        style: pw.TextStyle(
          fontWeight: pw.FontWeight.bold,
          color: wine,
          fontSize: 10,
        ),
      ),
    );
    pw.Widget summaryRow(
      String label,
      int value, {
      PdfColor? color,
      bool boldText = false,
      bool total = false,
    }) => pw.Container(
      padding: const pw.EdgeInsets.symmetric(vertical: 6),
      decoration: total
          ? pw.BoxDecoration(
              border: pw.Border(
                top: pw.BorderSide(color: wine, width: 1),
                bottom: pw.BorderSide(color: wine, width: 1),
              ),
            )
          : null,
      child: pw.Row(
        children: [
          pw.Expanded(
            child: pw.Text(
              label,
              style: pw.TextStyle(
                color: color ?? PdfColors.black,
                fontWeight: boldText
                    ? pw.FontWeight.bold
                    : pw.FontWeight.normal,
              ),
            ),
          ),
          pw.Text(
            _pdfMoney(value),
            style: pw.TextStyle(
              color: color ?? PdfColors.black,
              fontWeight: pw.FontWeight.bold,
              fontSize: total ? 11 : 9,
            ),
          ),
        ],
      ),
    );
    pw.Widget cell(String text, int column, {bool header = false}) =>
        pw.Padding(
          padding: const pw.EdgeInsets.symmetric(vertical: 9, horizontal: 6),
          child: pw.Align(
            alignment: column >= 4
                ? pw.Alignment.centerRight
                : column == 0 || column == 2 || column == 3
                ? pw.Alignment.center
                : pw.Alignment.centerLeft,
            child: pw.Text(
              text,
              style: pw.TextStyle(
                fontSize: 8,
                fontWeight: header || column == 6
                    ? pw.FontWeight.bold
                    : pw.FontWeight.normal,
              ),
            ),
          ),
        );
    final charges = invoice.charges;

    document.addPage(
      pw.MultiPage(
        pageFormat: PdfPageFormat.a4,
        margin: const pw.EdgeInsets.fromLTRB(30, 30, 30, 32),
        maxPages: 30,
        theme: invoiceTheme,
        header: (_) => pw.Column(
          children: [
            pw.Row(
              crossAxisAlignment: pw.CrossAxisAlignment.start,
              children: [
                pw.Expanded(
                  child: pw.Column(
                    crossAxisAlignment: pw.CrossAxisAlignment.start,
                    children: [
                      pw.Text(
                        'SHARANNOS',
                        style: pw.TextStyle(
                          font: pw.Font.times(),
                          color: wine,
                          fontSize: 23,
                          letterSpacing: 1.5,
                        ),
                      ),
                      pw.SizedBox(height: 7),
                      pw.Text(
                        'OPERATING SYSTEM FOR HOSPITALITY',
                        style: pw.TextStyle(
                          fontSize: 6.6,
                          color: gold,
                          letterSpacing: 1.1,
                        ),
                      ),
                    ],
                  ),
                ),
                pw.SizedBox(width: 12),
                pw.Expanded(
                  flex: 2,
                  child: pw.Column(
                    crossAxisAlignment: pw.CrossAxisAlignment.end,
                    children: [
                      pw.Container(
                        padding: const pw.EdgeInsets.symmetric(
                          horizontal: 12,
                          vertical: 7,
                        ),
                        decoration: pw.BoxDecoration(
                          color: wine,
                          borderRadius: pw.BorderRadius.circular(2),
                        ),
                        child: pw.Text(
                          'TAX INVOICE',
                          style: pw.TextStyle(
                            color: PdfColors.white,
                            fontWeight: pw.FontWeight.bold,
                            fontSize: 10,
                            letterSpacing: 1,
                          ),
                        ),
                      ),
                      pw.SizedBox(height: 7),
                      pw.Text(
                        'No: ${invoice.number} · Date: ${_invoiceDate(invoice.generatedAt)}',
                        textAlign: pw.TextAlign.right,
                        style: pw.TextStyle(fontSize: 8, color: muted),
                      ),
                    ],
                  ),
                ),
              ],
            ),
            pw.SizedBox(height: 14),
            pw.Container(height: 1, color: gold),
            pw.Padding(
              padding: const pw.EdgeInsets.symmetric(vertical: 9),
              child: pw.Text(
                DemoInvoice.disclaimer,
                style: pw.TextStyle(
                  color: wine,
                  fontWeight: pw.FontWeight.bold,
                  fontSize: 8,
                ),
              ),
            ),
          ],
        ),
        footer: (context) => pw.Column(
          children: [
            pw.Divider(color: rule, thickness: .5),
            pw.Row(
              crossAxisAlignment: pw.CrossAxisAlignment.center,
              children: [
                pw.Image(logo, width: 43, height: 32, fit: pw.BoxFit.contain),
                pw.SizedBox(width: 10),
                pw.Expanded(
                  child: pw.Text(
                    [
                      invoice.hotelName,
                      invoice.address,
                    ].where((s) => s.trim().isNotEmpty).join(' · '),
                    style: pw.TextStyle(fontSize: 7, color: muted),
                  ),
                ),
                pw.SizedBox(width: 12),
                pw.Column(
                  crossAxisAlignment: pw.CrossAxisAlignment.end,
                  children: [
                    pw.Text(
                      'Generated by SharannOS',
                      style: pw.TextStyle(fontSize: 7, color: gold),
                    ),
                    pw.SizedBox(height: 4),
                    pw.Text(
                      'Page ${context.pageNumber} of ${context.pagesCount}',
                      style: pw.TextStyle(fontSize: 7, color: muted),
                    ),
                  ],
                ),
              ],
            ),
          ],
        ),
        build: (_) => [
          pw.Container(
            padding: const pw.EdgeInsets.all(14),
            decoration: pw.BoxDecoration(
              color: PdfColor.fromHex('#FBF9F5'),
              border: pw.Border.all(color: rule, width: .6),
              borderRadius: pw.BorderRadius.circular(4),
            ),
            child: pw.Row(
              crossAxisAlignment: pw.CrossAxisAlignment.start,
              children: [
                pw.Expanded(
                  child: pw.Column(
                    crossAxisAlignment: pw.CrossAxisAlignment.start,
                    children: [
                      section('Billed To:'),
                      pw.Text(
                        invoice.guestName.trim().isEmpty
                            ? 'Guest name not supplied'
                            : invoice.guestName,
                        style: pw.TextStyle(
                          fontWeight: pw.FontWeight.bold,
                          fontSize: 11,
                        ),
                      ),
                      pw.SizedBox(height: 7),
                      detail('Room', invoice.room),
                      if (invoice.phone.isNotEmpty)
                        detail('Phone', invoice.phone),
                      if (invoice.email.isNotEmpty)
                        detail('Email', invoice.email),
                      if (invoice.company.isNotEmpty)
                        detail('Company', invoice.company),
                      if (invoice.suppliedGstin.isNotEmpty)
                        detail(
                          'Supplied GSTIN (unverified)',
                          invoice.suppliedGstin,
                        ),
                    ],
                  ),
                ),
                pw.SizedBox(width: 24),
                pw.Expanded(
                  child: pw.Column(
                    crossAxisAlignment: pw.CrossAxisAlignment.start,
                    children: [
                      section('Stay Particulars:'),
                      detail('Booking reference', invoice.reference),
                      detail('Arrival', _invoiceDate(invoice.checkIn)),
                      detail('Departure', _invoiceDate(invoice.checkOut)),
                      detail(
                        'Stay',
                        '${invoice.nights} night(s) · ${invoice.rooms} room(s)',
                      ),
                      detail(
                        'Guests',
                        '${invoice.adults} adult(s) · ${invoice.children} child(ren)',
                      ),
                      detail('Rate plan', invoice.plan),
                      detail('Booking status', invoice.bookingStatus),
                    ],
                  ),
                ),
              ],
            ),
          ),
          pw.SizedBox(height: 18),
          pw.Table(
            border: pw.TableBorder(
              horizontalInside: pw.BorderSide(color: rule, width: .5),
              bottom: pw.BorderSide(color: rule, width: .5),
            ),
            columnWidths: {
              0: const pw.FlexColumnWidth(.35),
              1: const pw.FlexColumnWidth(3),
              2: const pw.FlexColumnWidth(.8),
              3: const pw.FlexColumnWidth(.45),
              4: const pw.FlexColumnWidth(1.1),
              5: const pw.FlexColumnWidth(1),
              6: const pw.FlexColumnWidth(1.25),
            },
            children: [
              pw.TableRow(
                repeat: true,
                decoration: pw.BoxDecoration(color: beige),
                children: [
                  for (final (index, text) in [
                    '#',
                    'Description',
                    'SAC / HSN',
                    'Qty',
                    'Rate',
                    'GST Tax',
                    'Total (INR)',
                  ].indexed)
                    cell(text, index, header: true),
                ],
              ),
              for (final (index, line) in charges.indexed)
                pw.TableRow(
                  children: [
                    cell('${index + 1}', 0),
                    cell(line.description, 1),
                    cell('—', 2),
                    cell(line.quantity?.toString() ?? '—', 3),
                    cell(line.rate == null ? '—' : _pdfMoney(line.rate!), 4),
                    cell(_pdfMoney(line.tax), 5),
                    cell(_pdfMoney(line.total), 6),
                  ],
                ),
            ],
          ),
          pw.SizedBox(height: 7),
          pw.Text(
            'SAC/HSN not supplied. Quantities/rates appear only when derivable '
            'from the stored demo data; — means unavailable.',
            style: pw.TextStyle(fontSize: 7, color: muted),
          ),
          if (invoice.quote.lines.any((l) => l.requestOnly)) ...[
            pw.SizedBox(height: 10),
            section('Requests — not charged'),
            for (final line in invoice.quote.lines.where((l) => l.requestOnly))
              pw.Text(
                '${line.title}${line.notes.isEmpty ? '' : ' · ${line.notes}'}',
              ),
          ],
          pw.SizedBox(height: 22),
          pw.Row(
            crossAxisAlignment: pw.CrossAxisAlignment.start,
            children: [
              pw.Expanded(
                child: pw.Column(
                  crossAxisAlignment: pw.CrossAxisAlignment.start,
                  children: [
                    section('Payment & important information'),
                    detail('Method', invoice.paymentMethod),
                    detail('Status (simulated)', invoice.paymentStatus),
                    if (invoice.cancelled)
                      pw.Text(
                        'Cancelled demo record. No refund or credit note issued.',
                      ),
                    pw.SizedBox(height: 8),
                    pw.Text(
                      invoice.quote.interState
                          ? 'Booking IGST: ${_pdfMoney(invoice.quote.igst)}'
                          : 'Booking CGST: ${_pdfMoney(invoice.quote.cgst)}\n'
                                'Booking SGST: ${_pdfMoney(invoice.quote.sgst)}',
                      style: pw.TextStyle(fontSize: 8, color: muted),
                    ),
                    if (invoice.dining.isNotEmpty)
                      pw.Text(
                        'Dining GST: ${_pdfMoney(invoice.diningTax)}',
                        style: pw.TextStyle(fontSize: 8, color: muted),
                      ),
                  ],
                ),
              ),
              pw.SizedBox(width: 24),
              pw.SizedBox(
                width: 238,
                child: pw.Column(
                  children: [
                    summaryRow('Taxable Subtotal:', invoice.subtotal),
                    summaryRow('GST:', invoice.tax),
                    summaryRow('Discount:', -invoice.discount, color: wine),
                    summaryRow(
                      'Grand Total:',
                      invoice.total,
                      color: wine,
                      boldText: true,
                      total: true,
                    ),
                    summaryRow('Settled / Paid:', invoice.paid, color: green),
                    summaryRow(
                      'Balance Due:',
                      invoice.outstanding,
                      boldText: true,
                    ),
                  ],
                ),
              ),
            ],
          ),
          pw.SizedBox(height: 18),
          section('Cancellation policy — legacy demo example'),
          pw.Text(invoice.policy, style: const pw.TextStyle(fontSize: 8)),
          pw.SizedBox(height: 4),
          pw.Text(
            invoice.policyNote,
            style: pw.TextStyle(fontSize: 7, color: muted),
          ),
          if (invoice.preferences.isNotEmpty) ...[
            pw.SizedBox(height: 8),
            detail('Preferences', invoice.preferences),
          ],
          if (invoice.requests.isNotEmpty) detail('Requests', invoice.requests),
          if (invoice.cancellationReason.isNotEmpty)
            detail('Cancellation reason', invoice.cancellationReason),
        ],
      ),
    );
    return document.save();
  }
}

String _invoiceDate(DateTime date) {
  const months = [
    'Jan',
    'Feb',
    'Mar',
    'Apr',
    'May',
    'Jun',
    'Jul',
    'Aug',
    'Sep',
    'Oct',
    'Nov',
    'Dec',
  ];
  return '${date.day.toString().padLeft(2, '0')} ${months[date.month - 1]} ${date.year}';
}

/// Indian grouping is presentation only; all arithmetic stays in integer paise.
String _pdfMoney(int paise) {
  final value = paise.abs();
  final rupees = (value ~/ 100).toString();
  var grouped = rupees;
  if (rupees.length > 3) {
    final prefix = rupees
        .substring(0, rupees.length - 3)
        .replaceAllMapped(
          RegExp(r'(\d)(?=(\d{2})+$)'),
          (match) => '${match[1]},',
        );
    grouped = '$prefix,${rupees.substring(rupees.length - 3)}';
  }
  return '${paise < 0 ? '-' : ''}₹$grouped.${(value % 100).toString().padLeft(2, '0')}';
}

/// Android uses scoped content URIs and the system Save As picker. No broad
/// storage permission, file:// URL or platform dependency is needed.
class DemoInvoiceFiles {
  const DemoInvoiceFiles();
  static const channel = MethodChannel(
    'com.sharannos.customer_mobile/invoices',
  );

  Future<void> open(Uint8List bytes, String fileName) => channel
      .invokeMethod<void>('openPdf', {'bytes': bytes, 'fileName': fileName});

  Future<String?> download(Uint8List bytes, String fileName) =>
      channel.invokeMethod<String>('downloadPdf', {
        'bytes': bytes,
        'fileName': fileName,
      });
}
