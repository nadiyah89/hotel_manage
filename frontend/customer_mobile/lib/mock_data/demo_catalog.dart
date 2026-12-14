import '../models/customer_models.dart';

const demoHotels = [
  DemoHotel(
    'jaipur',
    'Jaipur Palace · Demo',
    'Jaipur',
    'Warm courtyards and quiet suites. A fictional stay using illustrative photographs from the legacy project.',
    'Illustrative Palace Road, Jaipur',
    [
      'assets/hotels/jaipur.jpg',
      'assets/hotels/suite.jpg',
      'assets/hotels/dining.jpg',
    ],
    ['Wi-Fi', 'Dining', 'Spa', 'Parking', 'Laundry'],
    [
      DemoRoom(
        'courtyard',
        'Courtyard Room',
        2,
        1,
        3,
        ['assets/hotels/bedroom.jpg'],
        [
          DemoRatePlan(
            'room-only',
            'Room only',
            450000,
            'Demo room-only tariff; enhancements selected separately.',
          ),
          DemoRatePlan(
            'breakfast',
            'Breakfast stay',
            510000,
            'Demo tariff includes breakfast for the selected adult occupancy.',
          ),
        ],
      ),
      DemoRoom(
        'suite',
        'Palace Suite',
        3,
        2,
        2,
        ['assets/hotels/suite.jpg', 'assets/hotels/living.jpg'],
        [
          DemoRatePlan(
            'suite-rate',
            'Suite stay',
            950000,
            'Illustrative suite tariff.',
          ),
        ],
      ),
      DemoRoom(
        'sold-out',
        'Garden Room',
        2,
        0,
        0,
        ['assets/hotels/living.jpg'],
        [
          DemoRatePlan(
            'garden-rate',
            'Garden stay',
            380000,
            'Demonstrates unavailable inventory.',
          ),
        ],
      ),
    ],
  ),
  DemoHotel(
    'udaipur',
    'Lake Retreat · Demo',
    'Udaipur',
    'A lakeside-inspired sample property. All availability and rates are local fixtures.',
    'Illustrative Lake Road, Udaipur',
    ['assets/hotels/udaipur.jpg', 'assets/hotels/living.jpg'],
    ['Wi-Fi', 'Dining', 'Pool'],
    [
      DemoRoom(
        'lake',
        'Lake View Room',
        2,
        1,
        4,
        ['assets/hotels/bedroom.jpg'],
        [
          DemoRatePlan(
            'lake-rate',
            'Lake retreat',
            680000,
            'Demo base tariff.',
          ),
        ],
      ),
    ],
  ),
  DemoHotel(
    'jodhpur',
    'Desert Residence · Demo',
    'Jodhpur',
    'A calm desert-inspired residence for the local UI demonstration.',
    'Illustrative Fort Road, Jodhpur',
    ['assets/hotels/jodhpur.jpg', 'assets/hotels/suite.jpg'],
    ['Wi-Fi', 'Parking', 'Dining'],
    [
      DemoRoom(
        'desert',
        'Desert Room',
        2,
        1,
        3,
        ['assets/hotels/living.jpg'],
        [
          DemoRatePlan(
            'desert-rate',
            'Desert stay',
            420000,
            'Demo base tariff.',
          ),
        ],
      ),
    ],
  ),
];

const demoEnhancements = [
  Enhancement(
    'transfer',
    'Airport transfer',
    'Local example; transfer details are requested separately.',
    180000,
    PriceBasis.booking,
  ),
  Enhancement(
    'parking',
    'Reserved parking',
    'Demo per-night enhancement.',
    25000,
    PriceBasis.night,
  ),
  Enhancement(
    'welcome',
    'Welcome experience',
    'Demo per-adult enhancement.',
    40000,
    PriceBasis.guest,
  ),
  Enhancement(
    'dinner',
    'Dinner experience',
    'Demo per-adult, per-night dining enhancement.',
    90000,
    PriceBasis.guestNight,
    taxBps: 500,
  ),
  Enhancement(
    'celebration',
    'Celebration setup',
    'Request only; hotel confirmation and pricing required.',
    0,
    PriceBasis.request,
    guaranteed: false,
  ),
  Enhancement(
    'early',
    'Early arrival / late departure',
    'Request only. No time or fee is guaranteed.',
    0,
    PriceBasis.request,
    guaranteed: false,
  ),
  Enhancement(
    'bed',
    'Extra bedding preference',
    'Request only, subject to room capacity and hotel confirmation.',
    0,
    PriceBasis.request,
    guaranteed: false,
  ),
];

const demoMenu = [
  MenuItem(
    'dal',
    'Dal Makhani',
    'Indian',
    42000,
    'assets/food/dal.jpg',
    allergens: 'Milk',
  ),
  MenuItem(
    'chicken',
    'Butter Chicken',
    'Indian',
    65000,
    'assets/food/chicken.jpg',
    vegetarian: false,
    allergens: 'Milk, nuts',
  ),
  MenuItem(
    'naan',
    'Garlic Naan',
    'Breads',
    12000,
    'assets/food/naan.jpg',
    allergens: 'Gluten, milk',
  ),
  MenuItem(
    'sweet',
    'Gulab Jamun',
    'Desserts',
    24000,
    'assets/food/dessert.jpg',
    allergens: 'Milk, gluten',
  ),
  MenuItem(
    'sold',
    'Chef special',
    'Indian',
    75000,
    'assets/food/chicken.jpg',
    vegetarian: false,
    available: false,
    allergens: 'Ask the dining team',
  ),
];

const serviceSpecs = [
  ServiceSpec(
    'water',
    'Drinking water',
    'Request drinking water for the room.',
    ['Quantity'],
  ),
  ServiceSpec('towels', 'Extra towels', 'Request fresh towels for your room.', [
    'Quantity',
  ]),
  ServiceSpec(
    'linen',
    'Linen & pillows',
    'Request fresh linen or extra pillows.',
    ['Items required', 'Quantity'],
  ),
  ServiceSpec('toiletries', 'Toiletries', 'Request in-room essentials.', [
    'Items required',
  ]),
  ServiceSpec('turndown', 'Turndown', 'Request evening room preparation.', [
    'Preferred time',
  ]),
  ServiceSpec('cleaning', 'Room cleaning', 'Request housekeeping assistance.', [
    'Preferred time',
  ]),
  ServiceSpec(
    'concierge',
    'Concierge',
    'Recommendations and itinerary assistance.',
    ['Request details'],
  ),
  ServiceSpec(
    'dining',
    'Dining assistance',
    'Allergies, meal preferences and dining support.',
    ['Request details'],
  ),
  ServiceSpec(
    'transfer',
    'Airport / local transfer',
    'Send a transfer inquiry; no vehicle is actually dispatched.',
    [
      'Pickup location',
      'Drop location',
      'Preferred date / time',
      'Passengers',
      'Flight / train reference (optional)',
    ],
  ),
  ServiceSpec(
    'valet',
    'Valet retrieval',
    'Request vehicle retrieval using a demo ticket.',
    ['Ticket number', 'Preferred time'],
  ),
  ServiceSpec('wake', 'Wake-up call', 'Request a wake-up time.', [
    'Wake-up time',
  ]),
  ServiceSpec(
    'luggage',
    'Luggage assistance',
    'Request bell-desk assistance.',
    ['Number of bags', 'Collection / delivery details'],
  ),
  ServiceSpec(
    'maintenance',
    'Maintenance',
    'Report AC, lighting, plumbing or room issues.',
    ['Issue details'],
  ),
  ServiceSpec(
    'frontdesk',
    'Front Desk assistance',
    'General stay support and questions.',
    ['Request details'],
  ),
  ServiceSpec(
    'wellness',
    'Wellness inquiry',
    'Ask about a therapy or wellness arrangement.',
    ['Request details'],
  ),
  ServiceSpec(
    'lost',
    'Lost item',
    'Local guest-assistance demo extension; not a claim of a public API.',
    ['Item description', 'Last seen location', 'Last seen date'],
  ),
  ServiceSpec(
    'occasion',
    'Special occasion',
    'Local concierge demo extension; availability and price unconfirmed.',
    ['Occasion', 'Occasion date', 'Request details'],
  ),
  ServiceSpec(
    'complaint',
    'Share a concern',
    'Local guest-feedback demo extension; no real message is sent.',
    ['Concern details'],
  ),
];

const laundryItems = {
  'Shirt': 10000,
  'Trousers': 15000,
  'Dress': 25000,
  'Jacket': 35000,
};
const spaTreatments = {
  'Relaxation massage · 60 min': 250000,
  'Ayurveda therapy · 90 min': 380000,
  'Foot ritual · 30 min': 120000,
};
const legacyCancellationExample =
    "Free cancellation up to 48 hours prior to arrival. Cancellations made within 48 hours may be subject to one night's room charge.";
